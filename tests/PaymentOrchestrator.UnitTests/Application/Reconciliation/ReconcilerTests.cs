using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Reconciliation;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Reconciliation;

public class ReconcilerTests
{
    private static readonly DateOnly Day = new(2031, 3, 10);
    private static readonly ReconciliationWindow Window = ReconciliationWindow.For(Day, TimeSpan.FromHours(1));
    private static readonly DateTimeOffset Noon = new(2031, 3, 10, 12, 0, 0, TimeSpan.Zero);

    // 1.9 %: a 1050 capture has a fee of 20.
    private static readonly ProcessorProfile Alpha = new("alpha", new HashSet<Currency> { Currency.USD }, 190, new Dictionary<Currency, long>());

    [Fact]
    public void Lines_that_match_the_records_leave_no_discrepancy()
    {
        var authorization = Guid.CreateVersion7();

        var result = Compare(
            [Capture(authorization), Refund(authorization, 300), Refund(authorization, 300)],
            captures: [Ours(authorization)],
            refunds: [Ours(authorization, 300), Ours(authorization, 300)]);

        result.SettlementLines.ShouldBe(3);
        result.Matched.ShouldBe(3);
        result.Discrepancies.ShouldBeEmpty();
    }

    [Fact]
    public void A_capture_the_processor_settled_but_the_orchestrator_did_not_record_is_missing_in_our_records()
    {
        var line = Capture(Guid.CreateVersion7());

        var found = Compare([line]).Discrepancies.ShouldHaveSingleItem();

        found.ShouldBe(new Found(DiscrepancyKind.MissingInOurRecords, ReconciledOperation.Capture, line, null));
    }

    [Fact]
    public void A_capture_the_orchestrator_recorded_but_the_processor_did_not_settle_is_missing_in_settlement()
    {
        var ours = Ours(Guid.CreateVersion7());

        var found = Compare([], captures: [ours]).Discrepancies.ShouldHaveSingleItem();

        found.ShouldBe(new Found(DiscrepancyKind.MissingInSettlement, ReconciledOperation.Capture, null, ours));
    }

    [Fact]
    public void A_record_of_the_margin_belongs_to_another_day_and_is_not_reported()
    {
        Compare([], captures: [Ours(Guid.CreateVersion7(), onDay: false)], refunds: [Ours(Guid.CreateVersion7(), 300, onDay: false)])
            .Discrepancies.ShouldBeEmpty();
    }

    [Fact]
    public void A_capture_settled_just_before_midnight_and_recorded_just_after_is_no_discrepancy()
    {
        var authorization = Guid.CreateVersion7();
        var beforeMidnight = Capture(authorization) with { SettledAt = Window.DayStart.AddSeconds(-1) };

        // The day's reconciliation: the processor's line is in the previous day's file.
        Compare([], previous: [beforeMidnight], captures: [Ours(authorization)]).Discrepancies.ShouldBeEmpty();

        // The previous day's: its line matches a record of the margin after it.
        Compare([beforeMidnight], captures: [Ours(authorization, onDay: false)]).Discrepancies.ShouldBeEmpty();
    }

    [Fact]
    public void A_line_of_the_previous_day_outside_the_margin_does_not_match()
    {
        var authorization = Guid.CreateVersion7();
        var longBefore = Capture(authorization) with { SettledAt = Window.From.AddSeconds(-1) };

        Compare([], previous: [longBefore], captures: [Ours(authorization)])
            .Discrepancies.ShouldHaveSingleItem().Kind.ShouldBe(DiscrepancyKind.MissingInSettlement);
    }

    [Theory]
    [InlineData(1000, Currency.USD)]
    [InlineData(1050, Currency.ARS)]
    public void A_capture_with_another_amount_or_currency_is_an_amount_mismatch(long amount, Currency currency)
    {
        var authorization = Guid.CreateVersion7();
        var ours = Ours(authorization) with { Amount = new Money(amount, currency) };

        Compare([Capture(authorization)], captures: [ours]).Discrepancies.ShouldHaveSingleItem().Kind.ShouldBe(DiscrepancyKind.AmountMismatch);
    }

    [Fact]
    public void A_fee_other_than_the_agreed_rate_is_a_fee_mismatch()
    {
        var authorization = Guid.CreateVersion7();
        var line = Capture(authorization) with { Fee = 25 };

        var found = Compare([line], captures: [Ours(authorization)]).Discrepancies.ShouldHaveSingleItem();

        found.Kind.ShouldBe(DiscrepancyKind.FeeMismatch);
        found.ExpectedFee.ShouldBe(20);
    }

    [Fact]
    public void A_capture_of_a_processor_whose_fee_is_not_known_is_compared_by_amount_only()
    {
        var unknownFee = Alpha with { FeeBasisPoints = null, TokenPrefix = "own" };
        var (right, wrong) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        var result = Compare(
            [Capture(right) with { Fee = 87 }, Capture(wrong) with { Amount = 1150, Fee = 87 }],
            captures: [Ours(right), Ours(wrong)],
            profile: unknownFee);

        result.Matched.ShouldBe(1);
        var found = result.Discrepancies.ShouldHaveSingleItem();
        found.Kind.ShouldBe(DiscrepancyKind.AmountMismatch);
        found.AuthorizationId.ShouldBe(wrong);
    }

    [Fact]
    public void A_refund_left_on_each_side_of_one_authorization_is_an_amount_mismatch()
    {
        var authorization = Guid.CreateVersion7();
        var line = Refund(authorization, 300);
        var ours = Ours(authorization, 200);

        var found = Compare([line], captures: [], refunds: [ours]).Discrepancies.ShouldHaveSingleItem();

        found.ShouldBe(new Found(DiscrepancyKind.AmountMismatch, ReconciledOperation.Refund, line, ours));
    }

    [Fact]
    public void Refunds_missing_on_either_side_are_reported_on_that_side()
    {
        var settled = Refund(Guid.CreateVersion7(), 300);
        var recorded = Ours(Guid.CreateVersion7(), 200);

        var found = Compare([settled], refunds: [recorded]).Discrepancies;

        found.ShouldBe(
        [
            new Found(DiscrepancyKind.MissingInOurRecords, ReconciledOperation.Refund, settled, null),
            new Found(DiscrepancyKind.MissingInSettlement, ReconciledOperation.Refund, null, recorded),
        ]);
    }

    [Fact]
    public void A_refund_with_a_fee_is_a_fee_mismatch()
    {
        var authorization = Guid.CreateVersion7();

        var found = Compare([Refund(authorization, 300) with { Fee = 5 }], refunds: [Ours(authorization, 300)]).Discrepancies.ShouldHaveSingleItem();

        found.Kind.ShouldBe(DiscrepancyKind.FeeMismatch);
        found.ExpectedFee.ShouldBe(0);
    }

    [Fact]
    public void A_refund_settled_just_before_midnight_is_no_discrepancy()
    {
        var authorization = Guid.CreateVersion7();
        var line = Refund(authorization, 300) with { SettledAt = Window.DayStart.AddMinutes(-5) };

        Compare([], previous: [line], refunds: [Ours(authorization, 300)]).Discrepancies.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(PaymentStatus.Voided)]
    [InlineData(PaymentStatus.Expired)]
    [InlineData(PaymentStatus.Authorized)]
    [InlineData(PaymentStatus.Unknown)]
    public void A_settled_capture_of_a_payment_we_have_as_not_captured_is_a_status_mismatch(PaymentStatus status)
    {
        var line = Capture(Guid.CreateVersion7());
        var found = Compare([line]).Discrepancies.ShouldHaveSingleItem();

        var explained = Reconciler.WithPayment(found, Payment(line.AuthorizationId, status));

        explained.ShouldBe(new Found(DiscrepancyKind.StatusMismatch, ReconciledOperation.Capture, line, null, OurStatus: status));
    }

    [Theory]
    [InlineData(PaymentStatus.Captured)]
    [InlineData(PaymentStatus.PartiallyRefunded)]
    [InlineData(PaymentStatus.Refunded)]
    public void A_settled_capture_of_a_captured_payment_recorded_on_another_day_stays_missing_in_our_records(PaymentStatus status)
    {
        var line = Capture(Guid.CreateVersion7());
        var found = Compare([line]).Discrepancies.ShouldHaveSingleItem();

        Reconciler.WithPayment(found, Payment(line.AuthorizationId, status)).ShouldBe(found);
    }

    [Fact]
    public void Only_a_capture_missing_in_our_records_can_be_a_status_mismatch()
    {
        var authorization = Guid.CreateVersion7();
        var unknownPayment = Compare([Capture(authorization)]).Discrepancies.ShouldHaveSingleItem();
        var refund = Compare([Refund(authorization, 300)]).Discrepancies.ShouldHaveSingleItem();
        var notSettled = Compare([], captures: [Ours(authorization)]).Discrepancies.ShouldHaveSingleItem();
        var voided = Payment(authorization, PaymentStatus.Voided);

        Reconciler.WithPayment(unknownPayment, null).ShouldBe(unknownPayment);
        Reconciler.WithPayment(refund, voided).ShouldBe(refund);
        Reconciler.WithPayment(notSettled, voided).ShouldBe(notSettled);
    }

    private static ReconciliationResult Compare(
        IReadOnlyList<SettlementLine> day,
        IReadOnlyList<SettlementLine>? previous = null,
        IReadOnlyList<RecordedOperation>? captures = null,
        IReadOnlyList<RecordedOperation>? refunds = null,
        ProcessorProfile? profile = null) =>
        Reconciler.Compare(profile ?? Alpha, Window, day, previous ?? [], captures ?? [], refunds ?? []);

    private static SettlementLine Capture(Guid authorization) =>
        new(Guid.CreateVersion7(), authorization, SettlementLineType.Capture, 1050, Currency.USD, 20, Noon);

    private static SettlementLine Refund(Guid authorization, long amount) =>
        new(Guid.CreateVersion7(), authorization, SettlementLineType.Refund, amount, Currency.USD, 0, Noon);

    private static RecordedOperation Ours(Guid authorization, long amount = 1050, bool onDay = true) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), authorization, new Money(amount, Currency.USD), onDay);

    private static KnownPayment Payment(Guid authorization, PaymentStatus status) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), authorization, status);
}
