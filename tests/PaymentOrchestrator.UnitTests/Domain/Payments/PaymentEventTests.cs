using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Payments;

public class PaymentEventTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MerchantId = Guid.CreateVersion7();

    [Fact]
    public void A_new_payment_has_no_events_yet()
    {
        Payment().NewEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Each_status_change_records_an_event_with_the_payment_right_after_it()
    {
        var payment = Payment();
        payment.StartAttempt("alpha", Now);
        payment.Authorize(Now.AddSeconds(1));

        var authorized = payment.NewEvents.ShouldHaveSingleItem();

        authorized.Type.ShouldBe("payment.authorized");
        authorized.MerchantId.ShouldBe(MerchantId);
        authorized.PaymentId.ShouldBe(payment.Id);
        authorized.Status.ShouldBe(PaymentStatus.Authorized);
        authorized.Amount.ShouldBe(Usd(1000));
        authorized.RefundedAmount.ShouldBe(Usd(0));
        authorized.StatusReason.ShouldBeNull();
        authorized.Processor.ShouldBe("alpha");
        authorized.OccurredAt.ShouldBe(Now.AddSeconds(1));
    }

    [Fact]
    public void An_event_carries_the_fields_set_with_its_change()
    {
        var payment = Payment();
        payment.Decline("insufficient_funds", Now);

        payment.NewEvents.ShouldHaveSingleItem().StatusReason.ShouldBe("insufficient_funds");
    }

    [Fact]
    public void Each_refund_records_the_refunded_amount_after_it()
    {
        var payment = Payment();
        payment.Authorize(Now);
        payment.Capture(Now);

        payment.Refund(Usd(300), Now.AddDays(1));
        payment.Refund(Usd(700), Now.AddDays(2));

        payment.NewEvents.Select(paymentEvent => paymentEvent.Type)
            .ShouldBe(["payment.authorized", "payment.captured", "payment.partially_refunded", "payment.refunded"]);
        payment.NewEvents.Select(paymentEvent => paymentEvent.RefundedAmount.Amount).ShouldBe([0, 0, 300, 1000]);
        payment.NewEvents.Select(paymentEvent => paymentEvent.Id).Distinct().Count().ShouldBe(4);
        payment.NewEvents.Select(paymentEvent => paymentEvent.Number).ShouldBe([1, 2, 3, 4]);
        payment.LastEventNumber.ShouldBe(4);
    }

    [Fact]
    public void A_refused_change_records_nothing()
    {
        var payment = Payment();

        Should.Throw<InvalidPaymentTransitionException>(() => payment.Capture(Now));

        payment.NewEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Saved_events_are_no_longer_new()
    {
        var payment = Payment();
        payment.Authorize(Now);

        payment.ClearNewEvents();
        payment.Void(Now);

        payment.NewEvents.ShouldHaveSingleItem().Type.ShouldBe("payment.voided");
    }

    [Theory]
    [InlineData(PaymentStatus.Authorized, "payment.authorized")]
    [InlineData(PaymentStatus.Unknown, "payment.unknown")]
    [InlineData(PaymentStatus.PartiallyRefunded, "payment.partially_refunded")]
    public void The_type_is_the_new_status_in_snake_case(PaymentStatus status, string type)
    {
        PaymentEvent.TypeOf(status).ShouldBe(type);
    }

    [Fact]
    public void Every_type_fits_its_column()
    {
        Enum.GetValues<PaymentStatus>().ShouldAllBe(status => PaymentEvent.TypeOf(status).Length <= PaymentEvent.MaxTypeLength);
    }

    private static Payment Payment() => PaymentOrchestrator.Domain.Payments.Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);

    private static Money Usd(long amount) => new(amount, Currency.USD);
}
