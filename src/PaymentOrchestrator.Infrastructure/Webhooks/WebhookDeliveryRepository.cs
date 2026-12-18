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

    public Task<PaymentEvent> GetEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        context.Set<PaymentEvent>().AsNoTracking().SingleAsync(paymentEvent => paymentEvent.Id == eventId, cancellationToken);
}
