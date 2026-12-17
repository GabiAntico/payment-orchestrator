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
    /// A rule is invalid, or names a processor that does not exist or does not accept the rule's currency.
    /// </exception>
    /// <exception cref="ConcurrencyConflictException">Another request replaced the rules at the same time.</exception>
    public async Task<MerchantRouting> ReplaceAsync(
        Guid merchantId, IReadOnlyList<RoutingRule> rules, CancellationToken cancellationToken)
    {
        foreach (var rule in rules)
        {
            EnsureProcessorsCanServe(rule);
        }

        var now = timeProvider.GetUtcNow();
        var routing = await routings.FindForUpdateAsync(merchantId, cancellationToken);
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

            if (rule.Currency is { } currency && !processor.Profile.Supports(currency))
            {
                throw new DomainException(
                    DomainErrorCodes.ProcessorDoesNotAcceptCurrency, $"The processor '{name}' does not accept {currency}.");
            }
        }
    }
}
