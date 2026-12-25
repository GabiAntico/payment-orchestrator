using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>What the orchestrator knows about a processor: the currencies it accepts and what it charges.</summary>
/// <param name="Name">
/// The processor's stable id, such as <c>alpha</c>: stored on every payment it handles and used in routing
/// rules, so it never changes. 1 to 20 lowercase letters, digits or hyphens.
/// </param>
/// <param name="FeeBasisPoints">
/// The percentage fee, in hundredths of a percent: 190 is 1.9 %. Null when the orchestrator does not know it, which
/// only a processor with a <paramref name="TokenPrefix"/> can have: it is never compared with others by price.
/// </param>
/// <param name="FixedFees">A fee per payment on top of the percentage, by currency, in minor units.</param>
/// <param name="TokenPrefix">
/// Set when the processor only takes the tokens its own card form makes, written <c>prefix:…</c>: a payment with one
/// goes to this processor and to no other (D-055). 2 to 10 lowercase letters.
/// </param>
public sealed record ProcessorProfile(
    string Name,
    IReadOnlySet<Currency> Currencies,
    int? FeeBasisPoints,
    IReadOnlyDictionary<Currency, long> FixedFees,
    string? TokenPrefix = null)
{
    /// <summary>100 %: a fee can never be more than the payment.</summary>
    public const int MaxFeeBasisPoints = 10_000;

    private const decimal BasisPointsPerUnit = 10_000m;

    /// <summary>How long it holds the funds of an authorization nobody captures: then the payment expires (D-056).</summary>
    public TimeSpan AuthorizationLifetime { get; init; } = Payment.DefaultAuthorizationLifetime;

    /// <summary>Whether reconciliation can read its daily settlement files (D-033). One without them is left out.</summary>
    public bool PublishesSettlementFiles { get; init; } = true;

    /// <summary>Whether <see cref="Fee"/> can say what the processor charges.</summary>
    public bool IsFeeKnown => FeeBasisPoints is not null;

    /// <summary>Whether it only takes the tokens of its own card form.</summary>
    public bool TakesOnlyOwnTokens => TokenPrefix is not null;

    public bool Supports(Currency currency) => Currencies.Contains(currency);

    /// <summary>What the processor charges for a payment of this amount, rounded to the minor unit.</summary>
    /// <exception cref="InvalidOperationException">Its fee is not known: see <see cref="IsFeeKnown"/>.</exception>
    public Money Fee(Money amount)
    {
        if (!Supports(amount.Currency))
        {
            throw new ArgumentException($"The processor '{Name}' does not accept {amount.Currency}.", nameof(amount));
        }

        if (FeeBasisPoints is not { } feeBasisPoints)
        {
            throw new InvalidOperationException($"The fee of the processor '{Name}' is not known.");
        }

        // In decimal, which cannot overflow here: a long times an int can, and would wrap silently into a
        // tiny or negative fee. The fee is at most the amount plus the fixed fee; the conversion back to
        // long throws instead of wrapping if even that does not fit.
        var percentage = Math.Round((decimal)amount.Amount * feeBasisPoints / BasisPointsPerUnit, MidpointRounding.AwayFromZero);
        return new Money((long)(percentage + FixedFees.GetValueOrDefault(amount.Currency)), amount.Currency);
    }
}
