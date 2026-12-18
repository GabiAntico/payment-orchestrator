using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Webhooks;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Webhooks;

public class WebhookDeliveryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    [Fact]
    public void A_new_delivery_is_due_when_its_event_happened()
    {
        var paymentEvent = Event();

        var delivery = WebhookDelivery.For(paymentEvent);

        delivery.EventId.ShouldBe(paymentEvent.Id);
        delivery.MerchantId.ShouldBe(paymentEvent.MerchantId);
        delivery.Status.ShouldBe(WebhookDeliveryStatus.Pending);
        delivery.Attempts.ShouldBe(0);
        delivery.IsDue(Now.AddTicks(-1)).ShouldBeFalse();
        delivery.IsDue(Now).ShouldBeTrue();
    }

    [Fact]
    public void An_attempt_holds_the_delivery_until_its_lease_ends()
    {
        var delivery = WebhookDelivery.For(Event());

        delivery.TryStartAttempt(Now, Lease).ShouldBeTrue();

        delivery.Attempts.ShouldBe(1);
        delivery.LastAttemptAt.ShouldBe(Now);
        delivery.IsDue(Now.Add(Lease).AddTicks(-1)).ShouldBeFalse();
        delivery.TryStartAttempt(Now.AddSeconds(30), Lease).ShouldBeFalse();
        delivery.Attempts.ShouldBe(1);

        // The worker stopped before recording the result: the delivery is tried again.
        delivery.IsDue(Now.Add(Lease)).ShouldBeTrue();
    }

    [Fact]
    public void A_success_ends_the_delivery()
    {
        var delivery = WebhookDelivery.For(Event());
        delivery.TryStartAttempt(Now, Lease);

        delivery.Succeed(Now.AddSeconds(1), 204);

        delivery.Status.ShouldBe(WebhookDeliveryStatus.Succeeded);
        delivery.DeliveredAt.ShouldBe(Now.AddSeconds(1));
        delivery.LastResponseStatus.ShouldBe(204);
        delivery.IsDue(Now.AddDays(1)).ShouldBeFalse();
    }

    [Fact]
    public void Failed_attempts_are_retried_on_the_schedule_until_eight_have_failed()
    {
        var delivery = WebhookDelivery.For(Event());
        var now = Now;

        for (var attempt = 1; attempt <= WebhookDelivery.MaxAttempts; attempt++)
        {
            delivery.TryStartAttempt(now, Lease).ShouldBeTrue();
            delivery.Fail(now, 500, "The endpoint answered 500.", jitter: 0);
            if (attempt == WebhookDelivery.MaxAttempts)
            {
                break;
            }

            delivery.Status.ShouldBe(WebhookDeliveryStatus.Pending);
            delivery.NextAttemptAt.ShouldBe(now + WebhookDelivery.RetryDelays[attempt - 1]);
            now = delivery.NextAttemptAt;
        }

        // The last attempt about a day after the first: then the delivery is dead.
        delivery.Status.ShouldBe(WebhookDeliveryStatus.Failed);
        delivery.Attempts.ShouldBe(WebhookDelivery.MaxAttempts);
        (now - Now).ShouldBe(TimeSpan.FromHours(23) + TimeSpan.FromMinutes(36));
        delivery.IsDue(now.AddDays(1)).ShouldBeFalse();
        delivery.LastResponseStatus.ShouldBe(500);
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(0.5, 63)]
    [InlineData(1, 66)]
    public void Jitter_adds_up_to_a_tenth_of_the_delay(double jitter, int seconds)
    {
        var delivery = WebhookDelivery.For(Event());
        delivery.TryStartAttempt(Now, Lease);

        delivery.Fail(Now, null, "No answer within 10 seconds.", jitter);

        delivery.NextAttemptAt.ShouldBe(Now.AddSeconds(seconds));
        delivery.LastResponseStatus.ShouldBeNull();
    }

    [Fact]
    public void A_last_attempt_that_never_finished_leaves_the_delivery_dead()
    {
        var delivery = WebhookDelivery.For(Event());
        var now = Now;
        for (var attempt = 1; attempt < WebhookDelivery.MaxAttempts; attempt++)
        {
            delivery.TryStartAttempt(now, Lease);
            delivery.Fail(now, 500, "The endpoint answered 500.", jitter: 0);
            now = delivery.NextAttemptAt;
        }

        delivery.TryStartAttempt(now, Lease).ShouldBeTrue();

        delivery.TryStartAttempt(now.Add(Lease), Lease).ShouldBeFalse();
        delivery.Status.ShouldBe(WebhookDeliveryStatus.Failed);
        delivery.Attempts.ShouldBe(WebhookDelivery.MaxAttempts);
    }

    [Fact]
    public void A_long_error_is_cut_to_its_column()
    {
        var delivery = WebhookDelivery.For(Event());
        delivery.TryStartAttempt(Now, Lease);

        delivery.Fail(Now, 500, new string('x', 500), jitter: 0);

        delivery.LastError!.Length.ShouldBe(WebhookDelivery.MaxErrorLength);
    }

    [Fact]
    public void A_result_needs_a_running_attempt()
    {
        var delivery = WebhookDelivery.For(Event());

        Should.Throw<InvalidOperationException>(() => delivery.Succeed(Now, 200));
        Should.Throw<InvalidOperationException>(() => delivery.Fail(Now, 500, "error", jitter: 0));
    }

    [Fact]
    public void A_delivery_without_an_endpoint_is_skipped_for_good()
    {
        var delivery = WebhookDelivery.For(Event());

        delivery.Skip(Now);

        delivery.Status.ShouldBe(WebhookDeliveryStatus.Skipped);
        delivery.IsDue(Now.AddDays(1)).ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => delivery.Skip(Now));
    }

    [Fact]
    public void A_dead_delivery_can_be_redelivered_with_a_new_set_of_attempts()
    {
        var delivery = WebhookDelivery.For(Event());
        var now = Now;
        for (var attempt = 1; attempt <= WebhookDelivery.MaxAttempts; attempt++)
        {
            delivery.TryStartAttempt(now, Lease);
            delivery.Fail(now, 500, "The endpoint answered 500.", jitter: 0);
            now = delivery.NextAttemptAt;
        }

        delivery.Redeliver(now.AddDays(3), merchantHasEndpoint: true);

        delivery.Status.ShouldBe(WebhookDeliveryStatus.Pending);
        delivery.Attempts.ShouldBe(0);
        delivery.IsDue(now.AddDays(3)).ShouldBeTrue();
        delivery.LastResponseStatus.ShouldBe(500);
        delivery.TryStartAttempt(now.AddDays(3), Lease).ShouldBeTrue();
    }

    [Fact]
    public void A_delivered_or_skipped_delivery_can_be_redelivered()
    {
        var delivered = WebhookDelivery.For(Event());
        delivered.TryStartAttempt(Now, Lease);
        delivered.Succeed(Now, 200);
        var skipped = WebhookDelivery.For(Event());
        skipped.Skip(Now);

        delivered.Redeliver(Now.AddHours(1), merchantHasEndpoint: true);
        skipped.Redeliver(Now.AddHours(1), merchantHasEndpoint: true);

        delivered.IsDue(Now.AddHours(1)).ShouldBeTrue();
        delivered.DeliveredAt.ShouldBeNull();
        skipped.IsDue(Now.AddHours(1)).ShouldBeTrue();
    }

    [Fact]
    public void A_redelivery_needs_an_endpoint()
    {
        var delivery = WebhookDelivery.For(Event());
        delivery.TryStartAttempt(Now, Lease);
        delivery.Succeed(Now, 200);

        Should.Throw<DomainException>(() => delivery.Redeliver(Now, merchantHasEndpoint: false)).Code.ShouldBe(DomainErrorCodes.NoWebhookEndpoint);
        delivery.Status.ShouldBe(WebhookDeliveryStatus.Succeeded);
        delivery.DeliveredAt.ShouldBe(Now);
    }

    [Fact]
    public void A_pending_delivery_is_not_redelivered()
    {
        var delivery = WebhookDelivery.For(Event());
        delivery.TryStartAttempt(Now, Lease);

        Should.Throw<DomainException>(() => delivery.Redeliver(Now, merchantHasEndpoint: true)).Code.ShouldBe(DomainErrorCodes.WebhookDeliveryPending);
        Should.Throw<DomainException>(() => delivery.Redeliver(Now, merchantHasEndpoint: false)).Code.ShouldBe(DomainErrorCodes.WebhookDeliveryPending);
        delivery.Attempts.ShouldBe(1);
    }

    private static PaymentEvent Event()
    {
        var payment = Payment.Create(Guid.CreateVersion7(), new Money(1000, Currency.USD), "tok_approved", Now);
        payment.StartAttempt("alpha", Now);
        payment.Authorize(Now);
        return payment.NewEvents.ShouldHaveSingleItem();
    }
}
