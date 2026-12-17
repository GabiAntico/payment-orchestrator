using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Domain.Routing;

/// <summary>
/// One of a merchant's routing rules: the payments that match its conditions go to its processors, in
/// order (docs/PRODUCT.md, "Routing"). A condition left out matches every payment.
/// </summary>
public sealed class RoutingRule
{
    public const int MaxProcessors = 5;

    // For EF Core, which creates the object and then sets its properties.
    private RoutingRule() => Processors = [];

    private RoutingRule(Currency? currency, long? minAmount, long? maxAmount, string[] processors)
    {
        Currency = currency;
        MinAmount = minAmount;
        MaxAmount = maxAmount;
        Processors = processors;
    }

    /// <summary>Only payments in this currency; any currency when null.</summary>
    public Currency? Currency { get; private set; }

    /// <summary>Only payments of at least this amount, in minor units (inclusive).</summary>
    public long? MinAmount { get; private set; }

    /// <summary>Only payments of at most this amount, in minor units (inclusive).</summary>
    public long? MaxAmount { get; private set; }

    /// <summary>The processors to try, in order.</summary>
    public string[] Processors { get; private set; }

    /// <exception cref="DomainException">The rule is not valid.</exception>
    public static RoutingRule Create(Currency? currency, long? minAmount, long? maxAmount, IReadOnlyList<string> processors)
    {
        ArgumentNullException.ThrowIfNull(processors);
        if (processors.Count is 0 or > MaxProcessors || processors.Any(string.IsNullOrWhiteSpace))
        {
            throw new DomainException(
                DomainErrorCodes.InvalidRoutingProcessors, $"A routing rule needs 1 to {MaxProcessors} processors.");
        }

        if (processors.Distinct(StringComparer.Ordinal).Count() != processors.Count)
        {
            throw new DomainException(
                DomainErrorCodes.InvalidRoutingProcessors, "A routing rule cannot list the same processor twice.");
        }

        // 100 ARS and 100 USD are not the same amount: a range only makes sense in one currency.
        if ((minAmount is not null || maxAmount is not null) && currency is null)
        {
            throw new DomainException(
                DomainErrorCodes.AmountRangeNeedsCurrency, "An amount range needs a currency.");
        }

        if (minAmount < 0 || maxAmount < 0 || minAmount > maxAmount)
        {
            throw new DomainException(
                DomainErrorCodes.InvalidAmountRange, "The amounts must not be negative, and the minimum must not exceed the maximum.");
        }

        return new RoutingRule(currency, minAmount, maxAmount, [.. processors]);
    }

    public bool Matches(Money amount) =>
        (Currency is null || Currency == amount.Currency)
        && (MinAmount is null || amount.Amount >= MinAmount)
        && (MaxAmount is null || amount.Amount <= MaxAmount);
}
