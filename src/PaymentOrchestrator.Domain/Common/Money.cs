using System.Globalization;

namespace PaymentOrchestrator.Domain.Common;

/// <summary>
/// An amount of money: a whole number of minor units (cents) in one currency. Never a floating-point
/// number, which cannot represent most decimal amounts exactly (0.1 + 0.2 != 0.3).
/// </summary>
/// <remarks>
/// Immutable: every operation returns a new value. Operations between different currencies are
/// errors, never conversions. Amounts are never negative: a refund is a positive amount going back.
/// </remarks>
public readonly record struct Money
{
    // Both supported currencies use two decimals (ISO 4217 minor unit).
    private const int MinorUnitsPerUnit = 100;

    public Money(long amount, Currency currency)
    {
        if (!Enum.IsDefined(currency))
        {
            throw new ArgumentOutOfRangeException(nameof(currency), currency, "Unsupported currency.");
        }

        if (amount < 0)
        {
            throw new DomainException(DomainErrorCodes.NegativeAmount, "An amount of money cannot be negative.");
        }

        Amount = amount;
        Currency = currency;
    }

    /// <summary>The amount in minor units: 1050 is 10.50.</summary>
    public long Amount { get; }

    public Currency Currency { get; }

    public bool IsZero => Amount == 0;

    public static Money Zero(Currency currency) => new(0, currency);

    // checked: an overflow throws instead of silently wrapping around to a negative number.
    public static Money operator +(Money left, Money right) =>
        new(checked(left.Amount + SameCurrency(left, right).Amount), left.Currency);

    /// <exception cref="DomainException">The result would be negative, or the currencies differ.</exception>
    public static Money operator -(Money left, Money right) =>
        new(left.Amount - SameCurrency(left, right).Amount, left.Currency);

    public static bool operator >(Money left, Money right) => left.Amount > SameCurrency(left, right).Amount;

    public static bool operator <(Money left, Money right) => left.Amount < SameCurrency(left, right).Amount;

    public static bool operator >=(Money left, Money right) => left.Amount >= SameCurrency(left, right).Amount;

    public static bool operator <=(Money left, Money right) => left.Amount <= SameCurrency(left, right).Amount;

    /// <summary>For people and logs, e.g. <c>10.50 USD</c>. Not for parsing.</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Amount / MinorUnitsPerUnit}.{Amount % MinorUnitsPerUnit:D2} {Currency}");

    private static Money SameCurrency(Money left, Money right) =>
        left.Currency == right.Currency
            ? right
            : throw new DomainException(
                DomainErrorCodes.CurrencyMismatch, $"Cannot combine {left.Currency} and {right.Currency} amounts.");
}
