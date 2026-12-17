using System.Collections.Frozen;
using System.Text.RegularExpressions;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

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

        this.processors = all.ToFrozenDictionary(processor => processor.Profile.Name, StringComparer.Ordinal);
    }

    /// <summary>Every configured processor, by name.</summary>
    public IReadOnlyList<ProcessorProfile> Profiles =>
        [.. processors.Values.Select(processor => processor.Profile).OrderBy(profile => profile.Name, StringComparer.Ordinal)];

    /// <summary>
    /// The processors to try for a new payment, in order: those that accept its currency, cheapest for its
    /// amount first (docs/PRODUCT.md, "Routing"). Empty when none accepts the currency.
    /// </summary>
    public IReadOnlyList<IPaymentProcessor> Route(Money amount) =>
        [.. processors.Values
            .Where(processor => processor.Profile.Supports(amount.Currency))
            .OrderBy(processor => processor.Profile.Fee(amount).Amount)
            .ThenBy(processor => processor.Profile.Name, StringComparer.Ordinal)];

    /// <summary>The processor with this name, or null if it is no longer configured.</summary>
    public IPaymentProcessor? Find(string name) => processors.GetValueOrDefault(name);

    [GeneratedRegex("^[a-z0-9-]{1,20}$")]
    private static partial Regex ValidName();
}
