using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Application.Webhooks;

public interface IWebhookEndpointRepository
{
    void Add(WebhookEndpoint endpoint);

    void Remove(WebhookEndpoint endpoint);

    /// <summary>The merchant's endpoint, or null when it has none.</summary>
    Task<WebhookEndpoint?> FindAsync(Guid merchantId, CancellationToken cancellationToken);

    /// <summary>Like <see cref="FindAsync"/>, but tracked: changes to it are saved by the unit of work.</summary>
    Task<WebhookEndpoint?> FindForUpdateAsync(Guid merchantId, CancellationToken cancellationToken);
}
