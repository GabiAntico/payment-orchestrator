extern alias web;

using Shouldly;
using Display = web::PaymentOrchestrator.Web.Display;
using Tone = web::PaymentOrchestrator.Web.Tone;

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

    [Theory]
    [InlineData("Authorized", Tone.Info)]
    [InlineData("Captured", Tone.Success)]
    [InlineData("Unknown", Tone.Warning)]
    [InlineData("Declined", Tone.Danger)]
    [InlineData("Failed", Tone.Danger)]
    [InlineData("PartiallyRefunded", Tone.Refund)]
    [InlineData("Refunded", Tone.Refund)]
    [InlineData("Voided", Tone.Neutral)]
    [InlineData("Expired", Tone.Neutral)]
    [InlineData("SomethingNew", Tone.Neutral)]
    public void A_status_is_colored_by_what_it_asks_of_the_merchant(string status, Tone expected)
    {
        Display.PaymentTone(status).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Closed", Tone.Success)]
    [InlineData("HalfOpen", Tone.Warning)]
    [InlineData("Open", Tone.Danger)]
    public void A_circuit_is_green_when_it_takes_payments_and_red_when_it_skips_them(string circuit, Tone expected)
    {
        Display.CircuitTone(circuit).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Succeeded", Tone.Success)]
    [InlineData("Pending", Tone.Info)]
    [InlineData("Failed", Tone.Danger)]
    [InlineData("Skipped", Tone.Neutral)]
    public void A_delivery_is_green_when_it_arrived_and_red_when_it_gave_up(string status, Tone expected)
    {
        Display.DeliveryTone(status).ShouldBe(expected);
    }

    [Theory]
    [InlineData("MissingInSettlement", Tone.Danger)]
    [InlineData("AmountMismatch", Tone.Danger)]
    [InlineData("StatusMismatch", Tone.Danger)]
    [InlineData("FeeMismatch", Tone.Warning)]
    [InlineData("MissingInOurRecords", Tone.Warning)]
    public void A_discrepancy_is_red_when_money_is_missing_or_wrong(string kind, Tone expected)
    {
        Display.DiscrepancyTone(kind).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Authorized", "Authorized")]
    [InlineData("PartiallyRefunded", "Partially refunded")]
    [InlineData("HalfOpen", "Half open")]
    [InlineData("insufficient_funds", "insufficient funds")]
    public void A_code_is_shown_in_words(string code, string expected)
    {
        Display.Words(code).ShouldBe(expected);
    }

    [Fact]
    public void A_short_id_is_the_end_of_the_id_because_ids_made_together_start_alike()
    {
        Display.ShortId(Guid.Parse("01a2962c-52f6-79b3-b9d4-f89deac2ee00")).ShouldBe("…eac2ee00");
    }
}
