using PaymentOrchestrator.Domain.Common;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Common;

public class MoneyTests
{
    private static Money Usd(long amount) => new(amount, Currency.USD);

    private static Money Ars(long amount) => new(amount, Currency.ARS);

    [Fact]
    public void Adds_and_subtracts_amounts_of_the_same_currency()
    {
        (Usd(1050) + Usd(250)).ShouldBe(Usd(1300));
        (Usd(1050) - Usd(250)).ShouldBe(Usd(800));
        (Usd(1050) - Usd(1050)).IsZero.ShouldBeTrue();
    }

    [Fact]
    public void Compares_amounts_of_the_same_currency()
    {
        (Usd(2) > Usd(1)).ShouldBeTrue();
        (Usd(1) < Usd(2)).ShouldBeTrue();
        (Usd(2) >= Usd(2)).ShouldBeTrue();
        (Usd(2) <= Usd(1)).ShouldBeFalse();
    }

    [Fact]
    public void Equal_amount_and_currency_are_the_same_value()
    {
        Usd(100).ShouldBe(Usd(100));
        Usd(100).ShouldNotBe(Ars(100));
    }

    [Fact]
    public void Never_combines_different_currencies()
    {
        Should.Throw<DomainException>(() => Usd(100) + Ars(100)).Code.ShouldBe(DomainErrorCodes.CurrencyMismatch);
        Should.Throw<DomainException>(() => Usd(100) - Ars(100)).Code.ShouldBe(DomainErrorCodes.CurrencyMismatch);
        Should.Throw<DomainException>(() => Usd(100) > Ars(1)).Code.ShouldBe(DomainErrorCodes.CurrencyMismatch);
    }

    [Fact]
    public void Is_never_negative()
    {
        Should.Throw<DomainException>(() => Usd(-1)).Code.ShouldBe(DomainErrorCodes.NegativeAmount);
        Should.Throw<DomainException>(() => Usd(100) - Usd(101)).Code.ShouldBe(DomainErrorCodes.NegativeAmount);
    }

    [Fact]
    public void Rejects_an_unsupported_currency() =>
        Should.Throw<ArgumentOutOfRangeException>(() => new Money(100, (Currency)978));

    [Fact]
    public void Addition_overflow_throws_instead_of_wrapping_around() =>
        Should.Throw<OverflowException>(() => Usd(long.MaxValue) + Usd(1));

    [Theory]
    [InlineData(0, "0.00 USD")]
    [InlineData(5, "0.05 USD")]
    [InlineData(1050, "10.50 USD")]
    [InlineData(123456789, "1234567.89 USD")]
    public void Formats_minor_units_as_decimals(long amount, string expected) =>
        Usd(amount).ToString().ShouldBe(expected);
}
