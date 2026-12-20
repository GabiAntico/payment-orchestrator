using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Webhooks;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Webhooks;

internal sealed class WebhookDeliveryRepository(PaymentOrchestratorDbContext context) : IWebhookDeliveryRepository
{
    public async Task<IReadOnlyList<DueWebhookDelivery>> FindDueAsync(
        DateTimeOffset now, DueWebhookDelivery? after, int batchSize, CancellationToken cancellationToken)
    {
        var due = context.Set<WebhookDelivery>()
            .Where(delivery => delivery.Status == WebhookDeliveryStatus.Pending && delivery.NextAttemptAt <= now);
        if (after is not null)
        {
            due = due.Where(delivery => delivery.NextAttemptAt > after.NextAttemptAt
                || (delivery.NextAttemptAt == after.NextAttemptAt && delivery.Id.CompareTo(after.Id) > 0));
        }

        return await due
            .OrderBy(delivery => delivery.NextAttemptAt)
            .ThenBy(delivery => delivery.Id)
            .Take(batchSize)
            .Select(delivery => new DueWebhookDelivery(delivery.Id, delivery.NextAttemptAt))
            .ToListAsync(cancellationToken);
    }

    public Task<WebhookDelivery?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        context.Set<WebhookDelivery>().FirstOrDefaultAsync(delivery => delivery.Id == id, cancellationToken);

    public Task<WebhookEventDelivery?> FindForMerchantAsync(Guid merchantId, Guid eventId, CancellationToken cancellationToken) =>
        WithEvents(context.Set<WebhookDelivery>().Where(delivery => delivery.MerchantId == merchantId && delivery.EventId == eventId))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<WebhookEventDelivery>> ListForMerchantAsync(
        Guid merchantId, WebhookDeliveryStatus? status, Guid? afterEventId, int limit, CancellationToken cancellationToken)
    {
        var merchantDeliveries = context.Set<WebhookDelivery>().AsNoTracking().Where(delivery => delivery.MerchantId == merchantId);
        var page = status is null ? merchantDeliveries : merchantDeliveries.Where(delivery => delivery.Status == status);
        if (afterEventId is not null)
        {
            var after = await merchantDeliveries
                .Where(delivery => delivery.EventId == afterEventId)
                .Select(delivery => new { delivery.CreatedAt, delivery.Id })
                .FirstOrDefaultAsync(cancellationToken);
            if (after is null)
            {
                return [];
            }

            page = page.Where(delivery => delivery.CreatedAt < after.CreatedAt
                || (delivery.CreatedAt == after.CreatedAt && delivery.Id.CompareTo(after.Id) < 0));
        }

        return await WithEvents(page.OrderByDescending(delivery => delivery.CreatedAt).ThenByDescending(delivery => delivery.Id).Take(limit))
            .ToListAsync(cancellationToken);
    }

    public Task<PaymentEvent> GetEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        context.Set<PaymentEvent>().AsNoTracking().SingleAsync(paymentEvent => paymentEvent.Id == eventId, cancellationToken);

    private IQueryable<WebhookEventDelivery> WithEvents(IQueryable<WebhookDelivery> deliveries) =>
        deliveries.Join(
            context.Set<PaymentEvent>(),
            delivery => delivery.EventId,
            paymentEvent => paymentEvent.Id,
            (delivery, paymentEvent) => new WebhookEventDelivery(delivery, paymentEvent.PaymentId, paymentEvent.Type));
}
