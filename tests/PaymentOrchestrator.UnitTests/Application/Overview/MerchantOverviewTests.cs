using PaymentOrchestrator.Application.Overview;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Overview;

// From the database's totals to the panel's home page (D-048).
public class MerchantOverviewTests
{
    private static readonly DateOnly Day = new(2040, 1, 10);

    [Fact]
    public void The_approval_rate_counts_every_payment_the_issuer_approved_whatever_happened_next()
    {
        var overview = Overview(
            Totals(PaymentStatus.Captured, 3),
            Totals(PaymentStatus.Voided, 1),
            Totals(PaymentStatus.Expired, 1),
            Totals(PaymentStatus.Refunded, 1),
            Totals(PaymentStatus.Declined, 2),
            Totals(PaymentStatus.Unknown, 4),   // No answer yet: neither yes nor no.
            Totals(PaymentStatus.Failed, 5));   // Every processor was down: not the issuer's answer.

        overview.Payments.ShouldBe(17);
        overview.ApprovalRate.ShouldBe(0.75m); // 6 of 8.
    }

    [Fact]
    public void Without_an_issuers_answer_there_is_no_approval_rate()
    {
        Overview(Totals(PaymentStatus.Failed, 2)).ApprovalRate.ShouldBeNull();
        Overview().ApprovalRate.ShouldBeNull();
    }

    [Fact]
    public void Rates_are_rounded_to_four_places()
    {
        Overview(Totals(PaymentStatus.Authorized, 2), Totals(PaymentStatus.Declined, 1)).ApprovalRate.ShouldBe(0.6667m);
    }

    [Fact]
    public void Every_status_is_listed_in_lifecycle_order_with_its_count_in_any_currency()
    {
        var overview = Overview(
            Totals(PaymentStatus.Declined, 2),
            Totals(PaymentStatus.Authorized, 1, Currency.ARS),
            Totals(PaymentStatus.Authorized, 3));

        overview.Statuses.Select(status => status.Status).ShouldBe(Enum.GetValues<PaymentStatus>());
        overview.Statuses.Single(status => status.Status == PaymentStatus.Authorized).Count.ShouldBe(4);
        overview.Statuses.Single(status => status.Status == PaymentStatus.Declined).Count.ShouldBe(2);
        overview.Statuses.Where(status => status.Status is not (PaymentStatus.Authorized or PaymentStatus.Declined))
            .ShouldAllBe(status => status.Count == 0);
    }

    [Fact]
    public void Money_is_held_until_captured_and_kept_apart_by_currency()
    {
        var overview = Overview(
            Totals(PaymentStatus.Authorized, 2, amount: 3_000),
            Totals(PaymentStatus.Captured, 1, amount: 1_000),
            Totals(PaymentStatus.PartiallyRefunded, 1, amount: 2_000, refunded: 500),
            Totals(PaymentStatus.Refunded, 1, amount: 700, refunded: 700),
            Totals(PaymentStatus.Voided, 1, amount: 9_000),           // Released: neither held nor collected.
            Totals(PaymentStatus.Declined, 1, amount: 8_000),
            Totals(PaymentStatus.Authorized, 1, Currency.ARS, amount: 50_000));

        overview.Volumes.ShouldBe(
        [
            new CurrencyVolume(Currency.ARS, Held: 50_000, Captured: 0, Refunded: 0),
            new CurrencyVolume(Currency.USD, Held: 3_000, Captured: 3_700, Refunded: 1_200),
        ]);
    }

    private static MerchantOverview Overview(params PaymentTotals[] totals) => MerchantOverview.Create(Day, Day, totals, discrepancies: 0);

    private static PaymentTotals Totals(
        PaymentStatus status, long count, Currency currency = Currency.USD, long amount = 1_050, long refunded = 0) =>
        new(status, currency, count, amount, refunded);
}
