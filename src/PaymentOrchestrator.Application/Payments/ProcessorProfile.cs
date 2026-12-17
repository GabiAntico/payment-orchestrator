using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>What the orchestrator knows about a processor: the currencies it accepts and what it charges.</summary>
/// <param name="Name">
/// The processor's stable id, such as <c>alpha</c>: stored on every payment it handles and used in routing
/// rules, so it never changes. 1 to 20 lowercase letters, digits or hyphens.
/// </param>
/// <param name="FeeBasisPoints">The percentage fee, in hundredths of a percent: 190 is 1.9 %.</param>
/// <param name="FixedFees">A fee per payment on top of the percentage, by currency, in minor units.</param>
public sealed record ProcessorProfile(
    string Name,
    IReadOnlySet<Currency> Currencies,
    int FeeBasisPoints,
    IReadOnlyDictionary<Currency, long> FixedFees)
{
    private const decimal BasisPointsPerUnit = 10_000m;

    public bool Supports(Currency currency) => Currencies.Contains(currency);

    /// <summary>What the processor charges for a payment of this amount, rounded to the minor unit.</summary>
    public Money Fee(Money amount)
    {
        if (!Supports(amount.Currency))
        {
            throw new ArgumentException($"The processor '{Name}' does not accept {amount.Currency}.", nameof(amount));
        }

        var percentage = (long)Math.Round(amount.Amount * FeeBasisPoints / BasisPointsPerUnit, MidpointRounding.AwayFromZero);
        return new Money(percentage + FixedFees.GetValueOrDefault(amount.Currency), amount.Currency);
    }
}
