extern alias web;

using Shouldly;
using Display = web::PaymentOrchestrator.Web.Display;

namespace PaymentOrchestrator.UnitTests.Web;

// The panel turns what a person types into minor units: it must never round or guess (D-040).
public class DisplayTests
{
    [Theory]
    [InlineData("2.50", 250)]
    [InlineData("2.5", 250)]
    [InlineData("3", 300)]
    [InlineData(".5", 50)]
    [InlineData("0.01", 1)]
    [InlineData("1000000000000", 100_000_000_000_000)]
    public void An_amount_with_at_most_two_decimals_is_read_as_minor_units(string text, long expected)
    {
        Display.TryParseAmount(text, out var minorUnits).ShouldBeTrue();

        minorUnits.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("-1")]
    [InlineData("2.505")]
    [InlineData("0.001")]
    [InlineData("1e3")]
    [InlineData("1,50")]
    [InlineData("1,000.00")]
    [InlineData(" 2.50")]
    [InlineData("2.50 USD")]
    [InlineData("abc")]
    [InlineData("1000000000000.01")]
    [InlineData("99999999999999999999999999")]
    public void Anything_else_is_refused(string? text)
    {
        Display.TryParseAmount(text, out var minorUnits).ShouldBeFalse();

        minorUnits.ShouldBe(0);
    }

    [Fact]
    public void The_largest_amount_fits_in_minor_units()
    {
        (Display.MaxAmount * 100).ShouldBeLessThan(long.MaxValue);
    }

    [Theory]
    [InlineData(1050, "USD", "10.50 USD")]
    [InlineData(5, "ARS", "0.05 ARS")]
    [InlineData(123456789, "USD", "1,234,567.89 USD")]
    public void Minor_units_are_shown_with_two_decimals(long minorUnits, string currency, string expected)
    {
        Display.Money(minorUnits, currency).ShouldBe(expected);
    }
}
