using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Reconciliation;

public class SettlementFileTests
{
    private static readonly SettlementLine Capture = new(
        Guid.Parse("01a28a00-0000-7000-8000-000000000001"),
        Guid.Parse("01a28a00-0000-7000-8000-0000000000a1"),
        SettlementLineType.Capture,
        1050,
        Currency.USD,
        20,
        new DateTimeOffset(2031, 3, 10, 14, 30, 0, TimeSpan.Zero).AddTicks(1234567));

    private static readonly SettlementLine Refund = Capture with
    {
        Reference = Guid.Parse("01a28a00-0000-7000-8000-000000000002"),
        Type = SettlementLineType.Refund,
        Amount = 300,
        Fee = 0,
    };

    [Fact]
    public void A_file_is_a_header_and_one_line_per_movement()
    {
        SettlementFile.Format([Capture, Refund]).ShouldBe(
            """
            reference,authorization_id,type,amount,currency,fee,settled_at
            01a28a00-0000-7000-8000-000000000001,01a28a00-0000-7000-8000-0000000000a1,capture,1050,USD,20,2031-03-10T14:30:00.1234567Z
            01a28a00-0000-7000-8000-000000000002,01a28a00-0000-7000-8000-0000000000a1,refund,300,USD,0,2031-03-10T14:30:00.1234567Z

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_formatted_file_reads_back_the_same()
    {
        SettlementFile.Parse(SettlementFile.Format([Capture, Refund])).ShouldBe([Capture, Refund]);
        SettlementFile.Parse(SettlementFile.Format([])).ShouldBeEmpty();
    }

    [Fact]
    public void Windows_line_endings_are_read_too() =>
        SettlementFile.Parse(SettlementFile.Format([Capture]).ReplaceLineEndings("\r\n")).ShouldBe([Capture]);

    [Theory]
    [InlineData("reference,amount", "Line 1: expected the header")]
    [InlineData(SettlementFile.Header + "\nnot,enough", "Line 2: expected 7 fields, found 2")]
    [InlineData(SettlementFile.Header + "\n\n", "Line 2: expected 7 fields, found 1")]
    public void A_file_that_does_not_follow_the_format_is_refused(string file, string message) =>
        Should.Throw<FormatException>(() => SettlementFile.Parse(file)).Message.ShouldStartWith(message);

    [Theory]
    [InlineData("x,{1},capture,1050,USD,20,{2}", "the reference is not a UUID")]
    [InlineData("{0},{1},chargeback,1050,USD,20,{2}", "unknown type \"chargeback\"")]
    [InlineData("{0},{1},capture,-1050,USD,20,{2}", "the amount is not a whole number of minor units")]
    [InlineData("{0},{1},capture,10.50,USD,20,{2}", "the amount is not a whole number of minor units")]
    [InlineData("{0},{1},capture,1050,XYZ,20,{2}", "unknown currency \"XYZ\"")]
    [InlineData("{0},{1},capture,1050,840,20,{2}", "unknown currency \"840\"")]
    [InlineData("{0},{1},capture,1050,USD,20,2031-03-10 14:30", "settled_at is not a UTC timestamp")]
    public void A_line_that_does_not_follow_the_format_names_its_problem(string line, string problem)
    {
        var row = string.Format(
            System.Globalization.CultureInfo.InvariantCulture, line, Capture.Reference, Capture.AuthorizationId, "2031-03-10T14:30:00.0000000Z");

        Should.Throw<FormatException>(() => SettlementFile.Parse($"{SettlementFile.Header}\n{row}\n"))
            .Message.ShouldBe($"Line 2: {problem}.");
    }
}
