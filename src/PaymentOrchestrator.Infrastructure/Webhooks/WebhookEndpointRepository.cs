using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Domain.Webhooks;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Webhooks;

internal sealed class WebhookEndpointRepository(PaymentOrchestratorDbContext context) : IWebhookEndpointRepository
{
    public void Add(WebhookEndpoint endpoint) => context.Set<WebhookEndpoint>().Add(endpoint);

    public void Remove(WebhookEndpoint endpoint) => context.Set<WebhookEndpoint>().Remove(endpoint);

    public Task<WebhookEndpoint?> FindAsync(Guid merchantId, CancellationToken cancellationToken) =>
        context.Set<WebhookEndpoint>().AsNoTracking().FirstOrDefaultAsync(endpoint => endpoint.MerchantId == merchantId, cancellationToken);

    public Task<WebhookEndpoint?> FindForUpdateAsync(Guid merchantId, CancellationToken cancellationToken) =>
        context.Set<WebhookEndpoint>().FirstOrDefaultAsync(endpoint => endpoint.MerchantId == merchantId, cancellationToken);
}
