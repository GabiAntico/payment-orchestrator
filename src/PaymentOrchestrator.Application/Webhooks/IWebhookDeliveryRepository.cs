using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Application.Webhooks;

public interface IWebhookDeliveryRepository
{
    /// <summary>
    /// Pending deliveries due at <paramref name="now"/>, by <c>NextAttemptAt</c> then id, after
    /// <paramref name="after"/> (null for the first page).
    /// </summary>
    Task<IReadOnlyList<DueWebhookDelivery>> FindDueAsync(
        DateTimeOffset now, DueWebhookDelivery? after, int batchSize, CancellationToken cancellationToken);

    /// <summary>Tracked: changes to it are saved by the unit of work.</summary>
    Task<WebhookDelivery?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken);

    Task<PaymentEvent> GetEventAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>The delivery of one of the merchant's events, tracked; null when the event is not the merchant's or has none.</summary>
    Task<WebhookEventDelivery?> FindForMerchantAsync(Guid merchantId, Guid eventId, CancellationToken cancellationToken);

    /// <summary>
    /// The merchant's deliveries, newest first, optionally only those in <paramref name="status"/>. A page starts
    /// after the delivery of <paramref name="afterEventId"/>; an unknown cursor gives an empty page.
    /// </summary>
    Task<IReadOnlyList<WebhookEventDelivery>> ListForMerchantAsync(
        Guid merchantId, WebhookDeliveryStatus? status, Guid? afterEventId, int limit, CancellationToken cancellationToken);
}

/// <summary>A delivery with what a merchant needs to recognize its event.</summary>
public sealed record WebhookEventDelivery(WebhookDelivery Delivery, Guid PaymentId, string Type);

/// <summary>A delivery due now: where a page of the delivery job ends, and the next one starts.</summary>
public sealed record DueWebhookDelivery(Guid Id, DateTimeOffset NextAttemptAt);
