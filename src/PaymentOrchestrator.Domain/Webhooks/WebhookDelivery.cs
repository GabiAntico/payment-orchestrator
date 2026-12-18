using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Domain.Webhooks;

/// <summary>
/// Sending one payment event to its merchant's webhook endpoint (D-030). Created with the event, in the
/// same transaction (the outbox), then tried until the endpoint answers 2xx or the attempts run out.
/// </summary>
public sealed class WebhookDelivery
{
    public const int MaxAttempts = 8;

    public const int MaxErrorLength = 200;

    /// <summary>The wait after each failed attempt, before up to 10% of jitter: about 24 hours in all.</summary>
    public static readonly IReadOnlyList<TimeSpan> RetryDelays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(5),
        TimeSpan.FromHours(8),
        TimeSpan.FromHours(8),
    ];

    private const double MaxJitter = 0.1;

    // For EF Core, which creates the object and then sets its properties.
    private WebhookDelivery()
    {
    }

    private WebhookDelivery(PaymentEvent paymentEvent)
    {
        Id = Guid.CreateVersion7(paymentEvent.OccurredAt);
        MerchantId = paymentEvent.MerchantId;
        EventId = paymentEvent.Id;
        Status = WebhookDeliveryStatus.Pending;
        NextAttemptAt = paymentEvent.OccurredAt;
        CreatedAt = paymentEvent.OccurredAt;
        UpdatedAt = paymentEvent.OccurredAt;
    }

    public Guid Id { get; private set; }

    public Guid MerchantId { get; private set; }

    public Guid EventId { get; private set; }

    public WebhookDeliveryStatus Status { get; private set; }

    /// <summary>Attempts started, including one that is running or never finished.</summary>
    public int Attempts { get; private set; }

    /// <summary>
    /// When a pending delivery is due. While an attempt runs it is the end of its lease: if the worker
    /// stops before recording the result, the delivery is due again then.
    /// </summary>
    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset? LastAttemptAt { get; private set; }

    /// <summary>The HTTP status of the last answer; null when there was none (a timeout, a refused connection).</summary>
    public int? LastResponseStatus { get; private set; }

    /// <summary>Why the last attempt failed.</summary>
    public string? LastError { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static WebhookDelivery For(PaymentEvent paymentEvent)
    {
        ArgumentNullException.ThrowIfNull(paymentEvent);
        return new(paymentEvent);
    }

    public bool IsDue(DateTimeOffset now) => Status == WebhookDeliveryStatus.Pending && NextAttemptAt <= now;

    /// <summary>
    /// Claims the delivery for one attempt, until <paramref name="now"/> + <paramref name="lease"/>. False
    /// when it is not due, or when its attempts ran out: then it is <see cref="WebhookDeliveryStatus.Failed"/>
    /// (the last attempt never recorded its result).
    /// </summary>
    public bool TryStartAttempt(DateTimeOffset now, TimeSpan lease)
    {
        if (!IsDue(now))
        {
            return false;
        }

        UpdatedAt = now;
        if (Attempts >= MaxAttempts)
        {
            Status = WebhookDeliveryStatus.Failed;
            LastError = "The last attempt did not record its result.";
            return false;
        }

        Attempts++;
        LastAttemptAt = now;
        NextAttemptAt = now + lease;
        return true;
    }

    public void Succeed(DateTimeOffset now, int responseStatus)
    {
        EnsureAttemptRunning();
        Status = WebhookDeliveryStatus.Succeeded;
        LastResponseStatus = responseStatus;
        LastError = null;
        DeliveredAt = now;
        UpdatedAt = now;
    }

    /// <summary>
    /// Records a failed attempt: the delivery is due again after the next retry delay, or is
    /// <see cref="WebhookDeliveryStatus.Failed"/> when it was the last attempt.
    /// </summary>
    /// <param name="jitter">From 0 to 1: how much of the 10% jitter to add, so retries to one endpoint spread out.</param>
    public void Fail(DateTimeOffset now, int? responseStatus, string error, double jitter)
    {
        EnsureAttemptRunning();
        ArgumentOutOfRangeException.ThrowIfLessThan(jitter, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jitter, 1);
        LastResponseStatus = responseStatus;
        LastError = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
        UpdatedAt = now;
        if (Attempts >= MaxAttempts)
        {
            Status = WebhookDeliveryStatus.Failed;
            return;
        }

        NextAttemptAt = now + (RetryDelays[Attempts - 1] * (1 + (MaxJitter * jitter)));
    }

    /// <summary>
    /// Sends the event again, on request: due now, with a new set of attempts (D-031). The answer or error of
    /// the last attempt stays until the next one replaces it; <see cref="DeliveredAt"/> is cleared, since this
    /// delivery has not reached the endpoint yet.
    /// </summary>
    /// <exception cref="DomainException">
    /// The delivery is pending, so it goes out anyway (checked first); or the merchant has no endpoint to send it to.
    /// </exception>
    public void Redeliver(DateTimeOffset now, bool merchantHasEndpoint)
    {
        if (Status == WebhookDeliveryStatus.Pending)
        {
            throw new DomainException(
                DomainErrorCodes.WebhookDeliveryPending, "The delivery is pending: its next attempt is already scheduled.");
        }

        if (!merchantHasEndpoint)
        {
            throw new DomainException(
                DomainErrorCodes.NoWebhookEndpoint, "The merchant has no webhook endpoint: set one before redelivering.");
        }

        Status = WebhookDeliveryStatus.Pending;
        Attempts = 0;
        NextAttemptAt = now;
        DeliveredAt = null;
        UpdatedAt = now;
    }

    /// <summary>The merchant had no endpoint when the delivery was due: nothing is sent, now or later.</summary>
    public void Skip(DateTimeOffset now)
    {
        if (Status != WebhookDeliveryStatus.Pending)
        {
            throw new InvalidOperationException($"A {Status} delivery cannot be skipped.");
        }

        Status = WebhookDeliveryStatus.Skipped;
        UpdatedAt = now;
    }

    private void EnsureAttemptRunning()
    {
        if (Status != WebhookDeliveryStatus.Pending || Attempts == 0)
        {
            throw new InvalidOperationException("No attempt of this delivery is running.");
        }
    }
}
