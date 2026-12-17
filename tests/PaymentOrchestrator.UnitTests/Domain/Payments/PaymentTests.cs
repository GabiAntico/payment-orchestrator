using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;
using static PaymentOrchestrator.UnitTests.Domain.Payments.PaymentStateMachineTests;

namespace PaymentOrchestrator.UnitTests.Domain.Payments;

public class PaymentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MerchantId = Guid.CreateVersion7();

    private static Money Usd(long amount) => new(amount, Currency.USD);

    [Fact]
    public void A_new_payment_is_pending_and_belongs_to_its_merchant()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);

        payment.Status.ShouldBe(PaymentStatus.Pending);
        payment.MerchantId.ShouldBe(MerchantId);
        payment.Amount.ShouldBe(Usd(1000));
        payment.RefundedAmount.ShouldBe(Usd(0));
        payment.CreatedAt.ShouldBe(Now);
        payment.Id.Version.ShouldBe(7);
    }

    [Fact]
    public void A_pending_payment_is_routed_to_a_processor_once_and_keeps_it()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        payment.Processor.ShouldBeNull();

        payment.RouteTo("alpha");
        payment.Authorize(Now);

        payment.Processor.ShouldBe("alpha");
        Should.Throw<InvalidOperationException>(() => payment.RouteTo("bravo"));
        payment.Processor.ShouldBe("alpha");
    }

    [Theory]
    [InlineData("")]
    [InlineData("a-processor-name-longer-than-20")]
    public void A_processor_name_must_be_valid(string processor) =>
        Should.Throw<ArgumentException>(() => Payment.Create(MerchantId, Usd(1000), "tok_approved", Now).RouteTo(processor));

    [Fact]
    public void A_payment_of_zero_is_rejected() =>
        Should.Throw<DomainException>(() => Payment.Create(MerchantId, Usd(0), "tok_approved", Now))
            .Code.ShouldBe(DomainErrorCodes.InvalidPaymentAmount);

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_payment_needs_a_payment_method_token(string token) =>
        Should.Throw<ArgumentException>(() => Payment.Create(MerchantId, Usd(1000), token, Now));

    [Fact]
    public void A_payment_needs_a_merchant() =>
        Should.Throw<ArgumentException>(() => Payment.Create(Guid.Empty, Usd(1000), "tok_approved", Now));

    [Fact]
    public void Authorizing_starts_the_seven_day_authorization_window()
    {
        var payment = PaymentIn(PaymentStatus.Pending);

        payment.Authorize(Now);

        payment.AuthorizedAt.ShouldBe(Now);
        payment.AuthorizationExpiresAt.ShouldBe(Now.AddDays(7));
    }

    [Fact]
    public void An_unknown_payment_can_be_resolved_as_authorized_and_loses_its_reason()
    {
        var payment = PaymentIn(PaymentStatus.Unknown);
        payment.StatusReason.ShouldBe("processor_timeout");

        payment.Authorize(Now);

        payment.Status.ShouldBe(PaymentStatus.Authorized);
        payment.StatusReason.ShouldBeNull();
    }

    [Fact]
    public void A_decline_keeps_the_reason()
    {
        var payment = PaymentIn(PaymentStatus.Pending);

        payment.Decline("insufficient_funds", Now);

        payment.StatusReason.ShouldBe("insufficient_funds");
    }

    [Fact]
    public void A_reason_longer_than_100_characters_is_rejected_and_changes_nothing()
    {
        var payment = PaymentIn(PaymentStatus.Pending);

        Should.Throw<ArgumentException>(() => payment.Decline(new string('r', Payment.MaxStatusReasonLength + 1), Now));
        payment.Status.ShouldBe(PaymentStatus.Pending);
    }

    [Fact]
    public void Capture_is_rejected_once_the_authorization_expired()
    {
        var payment = PaymentIn(PaymentStatus.Authorized);

        Should.Throw<DomainException>(() => payment.Capture(payment.AuthorizationExpiresAt!.Value))
            .Code.ShouldBe(DomainErrorCodes.AuthorizationExpired);
        payment.Status.ShouldBe(PaymentStatus.Authorized);
    }

    [Fact]
    public void Capture_just_before_expiry_succeeds()
    {
        var payment = PaymentIn(PaymentStatus.Authorized);

        payment.Capture(payment.AuthorizationExpiresAt!.Value.AddTicks(-1));

        payment.Status.ShouldBe(PaymentStatus.Captured);
    }

    [Fact]
    public void An_authorization_cannot_expire_before_its_time()
    {
        var payment = PaymentIn(PaymentStatus.Authorized);

        Should.Throw<DomainException>(() => payment.Expire(payment.AuthorizationExpiresAt!.Value.AddTicks(-1)))
            .Code.ShouldBe(DomainErrorCodes.AuthorizationNotYetExpired);
        payment.Status.ShouldBe(PaymentStatus.Authorized);
    }

    [Fact]
    public void Partial_refunds_add_up_until_the_payment_is_fully_refunded()
    {
        var payment = PaymentIn(PaymentStatus.Captured);

        payment.Refund(Usd(300), Now);
        payment.Status.ShouldBe(PaymentStatus.PartiallyRefunded);
        payment.RefundableAmount.ShouldBe(Usd(700));

        payment.Refund(Usd(700), Now);
        payment.Status.ShouldBe(PaymentStatus.Refunded);
        payment.RefundedAmount.ShouldBe(Usd(1000));
        payment.RefundableAmount.ShouldBe(Usd(0));
        payment.Refunds.Select(refund => refund.Amount).ShouldBe([Usd(300), Usd(700)]);
    }

    [Fact]
    public void Refunds_can_never_exceed_the_captured_amount()
    {
        var payment = PaymentIn(PaymentStatus.PartiallyRefunded); // 3.00 of 10.00 refunded

        Should.Throw<DomainException>(() => payment.Refund(Usd(701), Now))
            .Code.ShouldBe(DomainErrorCodes.RefundExceedsCapturedAmount);
        payment.RefundedAmount.ShouldBe(Usd(300));
        payment.Refunds.Count.ShouldBe(1);
    }

    [Fact]
    public void A_refund_must_be_in_the_payment_currency_and_greater_than_zero()
    {
        var payment = PaymentIn(PaymentStatus.Captured);

        Should.Throw<DomainException>(() => payment.Refund(new Money(100, Currency.ARS), Now))
            .Code.ShouldBe(DomainErrorCodes.CurrencyMismatch);
        Should.Throw<DomainException>(() => payment.Refund(Usd(0), Now))
            .Code.ShouldBe(DomainErrorCodes.InvalidPaymentAmount);
        payment.Status.ShouldBe(PaymentStatus.Captured);
    }

    [Theory]
    [InlineData(PaymentStatus.Pending, PaymentStatus.Authorized, true)]
    [InlineData(PaymentStatus.Unknown, PaymentStatus.Declined, true)]
    [InlineData(PaymentStatus.Authorized, PaymentStatus.Refunded, false)]
    [InlineData(PaymentStatus.Declined, PaymentStatus.Authorized, false)]
    [InlineData(PaymentStatus.Refunded, PaymentStatus.PartiallyRefunded, false)]
    public void CanTransition_answers_from_the_transition_table(PaymentStatus from, PaymentStatus to, bool expected) =>
        Payment.CanTransition(from, to).ShouldBe(expected);
}
