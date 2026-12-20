using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Api.Webhooks;

/// <summary>How the delivery of one payment event to the merchant's webhook endpoint is going.</summary>
/// <param name="EventId">The event, and the <c>webhook-id</c> header of every attempt.</param>
/// <param name="Type">What happened, such as <c>payment.captured</c>.</param>
/// <param name="Status">Pending (an attempt is scheduled or running), Succeeded, Failed (every attempt failed) or Skipped (no endpoint when it was due).</param>
/// <param name="Attempts">Attempts made since the delivery was created or last redelivered; at most 8.</param>
/// <param name="NextAttemptAt">When the next attempt is due; only while Pending.</param>
/// <param name="LastResponseStatus">The HTTP status of the last answer; null when none came (a timeout, a refused connection).</param>
/// <param name="LastError">Why the last attempt failed.</param>
public sealed record WebhookEventDeliveryResponse(
    Guid EventId,
    Guid PaymentId,
    string Type,
    WebhookDeliveryStatus Status,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? LastAttemptAt,
    int? LastResponseStatus,
    string? LastError,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset CreatedAt)
{
    public static WebhookEventDeliveryResponse From(WebhookEventDelivery found)
    {
        var delivery = found.Delivery;
        return new(
            delivery.EventId,
            found.PaymentId,
            found.Type,
            delivery.Status,
            delivery.Attempts,
            delivery.Status == WebhookDeliveryStatus.Pending ? delivery.NextAttemptAt : null,
            delivery.LastAttemptAt,
            delivery.LastResponseStatus,
            delivery.LastError,
            delivery.DeliveredAt,
            delivery.CreatedAt);
    }
}

/// <param name="Items">Newest first.</param>
/// <param name="NextAfter">Pass it as <c>after</c> for the next page; null on the last page.</param>
public sealed record WebhookEventDeliveryPage(IReadOnlyList<WebhookEventDeliveryResponse> Items, Guid? NextAfter);
