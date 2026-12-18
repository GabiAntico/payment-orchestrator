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
}

/// <summary>A delivery due now: where a page of the delivery job ends, and the next one starts.</summary>
public sealed record DueWebhookDelivery(Guid Id, DateTimeOffset NextAttemptAt);
