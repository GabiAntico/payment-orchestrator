using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Routing;

namespace PaymentOrchestrator.Application.Routing;

/// <summary>Use cases for a merchant's routing rules (D-024).</summary>
public sealed class RoutingService(
    IMerchantRoutingRepository routings,
    ProcessorRouter processors,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    /// <summary>The merchant's rules; null when it never set any, so every payment takes the default route.</summary>
    public Task<MerchantRouting?> FindAsync(Guid merchantId, CancellationToken cancellationToken) =>
        routings.FindAsync(merchantId, cancellationToken);

    /// <summary>Replaces all of the merchant's rules at once.</summary>
    /// <exception cref="DomainException">
    /// A rule is invalid, or names a processor that does not exist, does not accept the rule's currency or takes only
    /// its own tokens.
    /// </exception>
    /// <param name="expectedRevision">
    /// The revision the rules were edited from (<see cref="MerchantRouting.RevisionOf"/>), or null to replace
    /// whatever is saved.
    /// </param>
    /// <exception cref="StaleRevisionException">The rules are no longer at <paramref name="expectedRevision"/>.</exception>
    /// <exception cref="ConcurrencyConflictException">Another request replaced the rules at the same time.</exception>
    public async Task<MerchantRouting> ReplaceAsync(
        Guid merchantId, IReadOnlyList<RoutingRule> rules, int? expectedRevision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var routing = await routings.FindForUpdateAsync(merchantId, cancellationToken);

        // Edited from rules that someone replaced since: saving would undo that change without anyone seeing it.
        // A save between this check and ours is caught by the version in the UPDATE (D-024).
        var current = MerchantRouting.RevisionOf(routing);
        if (expectedRevision is { } expected && expected != current)
        {
            throw new StaleRevisionException(expected, current);
        }

        foreach (var rule in rules)
        {
            EnsureProcessorsCanServe(rule);
        }

        var now = timeProvider.GetUtcNow();
        if (routing is null)
        {
            routing = MerchantRouting.Create(merchantId, rules, now);
            routings.Add(routing);
        }
        else
        {
            routing.Replace(rules, now);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException exception)
        {
            // The merchant's first rules, saved by two requests at once: one of them wins, as when
            // both replace existing rules (a version conflict).
            throw new ConcurrencyConflictException(exception);
        }

        return routing;
    }

    // Caught when the rules are saved, not when a payment is routed: a typo must not wait for a payment.
    private void EnsureProcessorsCanServe(RoutingRule rule)
    {
        foreach (var name in rule.Processors)
        {
            var processor = processors.Find(name)
                ?? throw new DomainException(DomainErrorCodes.UnknownProcessor, $"There is no processor named '{name}'.");

            if (processor.Profile.TakesOnlyOwnTokens)
            {
                throw new DomainException(
                    DomainErrorCodes.ProcessorTakesOnlyItsOwnTokens,
                    $"The processor '{name}' takes the payments made with its own card form, and only those: rules do not apply to it.");
            }

            if (rule.Currency is { } currency && !processor.Profile.Supports(currency))
            {
                throw new DomainException(
                    DomainErrorCodes.ProcessorDoesNotAcceptCurrency, $"The processor '{name}' does not accept {currency}.");
            }
        }
    }
}
