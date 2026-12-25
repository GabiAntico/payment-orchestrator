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
    public void An_unknown_payment_resolved_as_authorized_counts_from_when_its_latest_attempt_started()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        payment.StartAttempt("alpha", Now.AddSeconds(1));
        payment.CompleteAttempt(AttemptOutcome.Unavailable, null, Now.AddSeconds(2));
        payment.StartAttempt("charlie", Now.AddSeconds(3));
        payment.CompleteAttempt(AttemptOutcome.Timeout, null, Now.AddSeconds(33));
        payment.MarkUnknown("processor_timeout", Now.AddSeconds(33));

        payment.ResolveAsAuthorized(Now.AddMinutes(5));

        payment.Status.ShouldBe(PaymentStatus.Authorized);
        payment.AuthorizedAt.ShouldBe(Now.AddSeconds(3));
        payment.AuthorizationExpiresAt.ShouldBe(Now.AddSeconds(3) + Payment.DefaultAuthorizationLifetime);
        payment.StatusReason.ShouldBeNull();
        payment.UpdatedAt.ShouldBe(Now.AddMinutes(5));
    }

    [Fact]
    public void An_unknown_payment_without_attempts_counts_as_authorized_from_its_creation()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        payment.MarkUnknown("processing_interrupted", Now.AddMinutes(2));

        payment.ResolveAsAuthorized(Now.AddMinutes(5));

        payment.AuthorizedAt.ShouldBe(Now);
    }

    [Theory]
    [InlineData(PaymentStatus.Pending)]
    [InlineData(PaymentStatus.Authorized)]
    public void Only_an_unknown_payment_can_be_resolved(PaymentStatus status)
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        if (status == PaymentStatus.Authorized)
        {
            payment.Authorize(Now);
        }

        Should.Throw<InvalidOperationException>(() => payment.ResolveAsAuthorized(Now.AddMinutes(5)));
        payment.Status.ShouldBe(status);
    }

    [Fact]
    public void An_attempt_sends_the_payment_to_a_processor_by_a_new_reference()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        payment.Processor.ShouldBeNull();
        payment.ProcessorReference.ShouldBeNull();

        var attempt = payment.StartAttempt("alpha", Now);

        attempt.Number.ShouldBe(1);
        attempt.Outcome.ShouldBeNull();
        attempt.Id.ShouldNotBe(payment.Id);
        payment.Processor.ShouldBe("alpha");
        payment.ProcessorReference.ShouldBe(attempt.Id);
        payment.Attempts.ShouldBe([attempt]);
    }

    [Fact]
    public void After_an_unavailable_processor_the_next_one_can_be_tried()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        var first = payment.StartAttempt("alpha", Now);
        payment.CompleteAttempt(AttemptOutcome.Unavailable, null, Now.AddSeconds(1));

        var second = payment.StartAttempt("charlie", Now.AddSeconds(1));
        payment.CompleteAttempt(AttemptOutcome.Approved, null, Now.AddSeconds(3));
        payment.Authorize(Now.AddSeconds(3));

        first.Outcome.ShouldBe(AttemptOutcome.Unavailable);
        first.DurationMs.ShouldBe(1000);
        second.Number.ShouldBe(2);
        second.DurationMs.ShouldBe(2000);
        payment.Processor.ShouldBe("charlie");
        payment.ProcessorReference.ShouldBe(second.Id);
    }

    [Theory]
    [InlineData(AttemptOutcome.Approved)]
    [InlineData(AttemptOutcome.Declined)]
    [InlineData(AttemptOutcome.Timeout)]
    [InlineData(AttemptOutcome.Error)]
    public void No_other_processor_is_tried_after_an_answer_that_may_have_charged_or_was_final(AttemptOutcome outcome)
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        payment.StartAttempt("alpha", Now);
        payment.CompleteAttempt(outcome, outcome == AttemptOutcome.Declined ? "card_blocked" : null, Now);

        Should.Throw<InvalidOperationException>(() => payment.StartAttempt("bravo", Now));
        payment.Processor.ShouldBe("alpha");
        payment.Attempts.Count.ShouldBe(1);
    }

    [Fact]
    public void No_other_processor_is_tried_while_an_attempt_has_no_answer()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        payment.StartAttempt("alpha", Now);

        Should.Throw<InvalidOperationException>(() => payment.StartAttempt("bravo", Now));
    }

    [Fact]
    public void A_processed_payment_gets_no_more_attempts()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        payment.StartAttempt("alpha", Now);
        payment.CompleteAttempt(AttemptOutcome.Unavailable, null, Now);
        payment.Fail("no_processor_available", Now);

        Should.Throw<InvalidOperationException>(() => payment.StartAttempt("bravo", Now));
    }

    [Fact]
    public void An_attempt_gets_one_answer_only()
    {
        var payment = Payment.Create(MerchantId, Usd(1000), "tok_approved", Now);
        Should.Throw<InvalidOperationException>(() => payment.CompleteAttempt(AttemptOutcome.Approved, null, Now));
        payment.StartAttempt("alpha", Now);
        payment.CompleteAttempt(AttemptOutcome.Approved, null, Now);

        Should.Throw<InvalidOperationException>(() => payment.CompleteAttempt(AttemptOutcome.Declined, null, Now));
        payment.Attempts[0].Outcome.ShouldBe(AttemptOutcome.Approved);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a-processor-name-longer-than-20")]
    public void A_processor_name_must_be_valid(string processor) =>
        Should.Throw<ArgumentException>(() => Payment.Create(MerchantId, Usd(1000), "tok_approved", Now).StartAttempt(processor, Now));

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
    public void The_processors_own_id_belongs_to_the_attempt_and_never_changes()
    {
        var payment = Payment.Create(Guid.CreateVersion7(), Usd(1000), "tok_approved", Now);
        Should.Throw<InvalidOperationException>(() => payment.IdentifyAtProcessor("first-1"));
        payment.ProcessorPaymentId.ShouldBeNull();

        payment.StartAttempt("alpha", Now);
        payment.CompleteAttempt(AttemptOutcome.Unavailable, null, Now);
        payment.IdentifyAtProcessor("first-1");
        payment.ProcessorPaymentId.ShouldBe("first-1");

        payment.StartAttempt("bravo", Now);
        payment.ProcessorPaymentId.ShouldBeNull();
        payment.IdentifyAtProcessor("second-2");
        payment.IdentifyAtProcessor("second-2");

        payment.ProcessorPaymentId.ShouldBe("second-2");
        payment.Attempts.Select(attempt => attempt.ProcessorPaymentId).ShouldBe(["first-1", "second-2"]);
        Should.Throw<InvalidOperationException>(() => payment.IdentifyAtProcessor("third-3"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("ñandú")]
    public void A_processors_id_is_visible_ascii(string id)
    {
        var payment = Payment.Create(Guid.CreateVersion7(), Usd(1000), "tok_approved", Now);
        payment.StartAttempt("alpha", Now);

        Should.Throw<ArgumentException>(() => payment.IdentifyAtProcessor(id));
        Should.Throw<ArgumentException>(() => payment.IdentifyAtProcessor(new string('x', Payment.MaxProcessorPaymentIdLength + 1)));
        payment.IdentifyAtProcessor(new string('x', Payment.MaxProcessorPaymentIdLength));
    }

    [Fact]
    public void Authorizing_starts_the_seven_day_authorization_window()
    {
        var payment = PaymentIn(PaymentStatus.Pending);

        payment.Authorize(Now);

        payment.AuthorizedAt.ShouldBe(Now);
        payment.AuthorizationExpiresAt.ShouldBe(Now.AddDays(7));
    }

    [Fact]
    public void The_window_is_as_long_as_the_processor_holds_the_funds()
    {
        var authorized = PaymentIn(PaymentStatus.Pending);
        var resolved = PaymentIn(PaymentStatus.Unknown);

        authorized.Authorize(Now, TimeSpan.FromDays(5));
        resolved.ResolveAsAuthorized(Now.AddHours(1), TimeSpan.FromDays(5));

        authorized.AuthorizationExpiresAt.ShouldBe(Now.AddDays(5));
        resolved.AuthorizationExpiresAt.ShouldBe(resolved.AuthorizedAt!.Value.AddDays(5));
        Should.Throw<DomainException>(() => authorized.Capture(Now.AddDays(5))).Code.ShouldBe(DomainErrorCodes.AuthorizationExpired);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void The_window_cannot_be_empty(int seconds)
    {
        var payment = PaymentIn(PaymentStatus.Pending);

        Should.Throw<ArgumentOutOfRangeException>(() => payment.Authorize(Now, TimeSpan.FromSeconds(seconds)));
        payment.Status.ShouldBe(PaymentStatus.Pending);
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
