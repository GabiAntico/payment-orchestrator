using System.Collections.Frozen;
using System.Text.RegularExpressions;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Routing;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>
/// Knows every configured processor: chooses the route of a new payment, and finds the processor a
/// payment was sent to, which handles everything that happens to it afterwards (D-023).
/// </summary>
public sealed partial class ProcessorRouter
{
    private readonly FrozenDictionary<string, IPaymentProcessor> processors;

    public ProcessorRouter(IEnumerable<IPaymentProcessor> processors)
    {
        var all = processors.ToList();
        foreach (var processor in all)
        {
            if (!ValidName().IsMatch(processor.Profile.Name))
            {
                throw new ArgumentException(
                    $"The processor name '{processor.Profile.Name}' is invalid: 1 to {Payment.MaxProcessorLength} lowercase letters, digits or hyphens.",
                    nameof(processors));
            }

            if (processor.Profile.AuthorizationLifetime <= TimeSpan.Zero)
            {
                throw new ArgumentException(
                    $"The processor '{processor.Profile.Name}' must hold the funds of an authorization for some time.", nameof(processors));
            }

            if (processor.Profile.TokenPrefix is { } prefix && !ValidPrefix().IsMatch(prefix))
            {
                throw new ArgumentException(
                    $"The token prefix '{prefix}' of processor '{processor.Profile.Name}' is invalid: 2 to 10 lowercase letters.",
                    nameof(processors));
            }

            if (processor.Profile is { FeeBasisPoints: null, TakesOnlyOwnTokens: false })
            {
                throw new ArgumentException(
                    $"The processor '{processor.Profile.Name}' has no fee: routing compares it with the others by price.", nameof(processors));
            }

            if (processor.Profile.FeeBasisPoints is < 0 or > ProcessorProfile.MaxFeeBasisPoints
                || processor.Profile.FixedFees.Values.Any(fee => fee < 0))
            {
                throw new ArgumentException(
                    $"The fees of processor '{processor.Profile.Name}' are invalid: 0 to 100 % plus a fixed fee that is not negative.",
                    nameof(processors));
            }
        }

        var duplicate = all.GroupBy(processor => processor.Profile.Name).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Two processors are named '{duplicate.Key}'.", nameof(processors));
        }

        var samePrefix = all.Where(processor => processor.Profile.TakesOnlyOwnTokens)
            .GroupBy(processor => processor.Profile.TokenPrefix)
            .FirstOrDefault(group => group.Count() > 1);
        if (samePrefix is not null)
        {
            throw new ArgumentException($"Two processors take the tokens that start with '{samePrefix.Key}:'.", nameof(processors));
        }

        this.processors = all.ToFrozenDictionary(processor => processor.Profile.Name, StringComparer.Ordinal);
    }

    /// <summary>Every configured processor, by name.</summary>
    public IReadOnlyList<ProcessorProfile> Profiles =>
        [.. processors.Values.Select(processor => processor.Profile).OrderBy(profile => profile.Name, StringComparer.Ordinal)];

    /// <summary>
    /// The processors to try for a new payment, in order (docs/PRODUCT.md, "Routing"). A token that belongs to one
    /// processor leaves no choice: that one, or none when it is not configured or does not accept the currency. No
    /// other could charge it, and a simulated one would approve it without charging anyone (D-055). With a matching
    /// <paramref name="rule"/>, its processors that are configured and accept the currency, in the rule's
    /// order. Otherwise, or when none of them can take it, the default route: every processor that accepts
    /// the currency, cheapest for the amount first. Empty when none accepts the currency.
    /// </summary>
    public IReadOnlyList<IPaymentProcessor> Route(Money amount, string paymentMethodToken, RoutingRule? rule = null)
    {
        ArgumentNullException.ThrowIfNull(paymentMethodToken);
        if (TokenWithPrefix().Match(paymentMethodToken) is { Success: true } owned)
        {
            var prefix = owned.Groups["prefix"].Value;
            return [.. processors.Values.Where(processor => processor.Profile.TokenPrefix == prefix && processor.Profile.Supports(amount.Currency))];
        }

        if (rule is not null)
        {
            // A processor of the rule may have been removed since: a payment is never lost to stale rules.
            IReadOnlyList<IPaymentProcessor> chosen =
            [
                .. rule.Processors
                    .Select(Find)
                    .OfType<IPaymentProcessor>()
                    .Where(processor => CanTake(processor, amount.Currency)),
            ];
            if (chosen.Count > 0)
            {
                return chosen;
            }
        }

        return DefaultRoute(amount);
    }

    /// <summary>The processor with this name, or null if it is no longer configured.</summary>
    public IPaymentProcessor? Find(string name) => processors.GetValueOrDefault(name);

    private IReadOnlyList<IPaymentProcessor> DefaultRoute(Money amount) =>
        [.. processors.Values
            .Where(processor => CanTake(processor, amount.Currency))
            .OrderBy(processor => processor.Profile.Fee(amount).Amount)
            .ThenBy(processor => processor.Profile.Name, StringComparer.Ordinal)];

    // For a token of no processor in particular.
    private static bool CanTake(IPaymentProcessor processor, Currency currency) =>
        !processor.Profile.TakesOnlyOwnTokens && processor.Profile.Supports(currency);

    [GeneratedRegex("^[a-z]{2,10}$")]
    private static partial Regex ValidPrefix();

    [GeneratedRegex("^(?<prefix>[a-z]{2,10}):")]
    private static partial Regex TokenWithPrefix();

    [GeneratedRegex("^[a-z0-9-]{1,20}$")]
    private static partial Regex ValidName();
}
