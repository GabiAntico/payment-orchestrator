using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Application.Webhooks;

/// <summary>Use cases for a merchant's webhook endpoint (D-029).</summary>
public sealed class WebhookEndpointService(
    IWebhookEndpointRepository endpoints,
    WebhookUrlPolicy urlPolicy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    /// <summary>The merchant's endpoint, or null when it has none.</summary>
    public Task<WebhookEndpoint?> FindAsync(Guid merchantId, CancellationToken cancellationToken) =>
        endpoints.FindAsync(merchantId, cancellationToken);

    /// <summary>
    /// Creates the merchant's endpoint, with a new secret, or changes its URL and keeps its secret.
    /// <see cref="SetWebhookEndpointResult.Created"/> says which: only a new endpoint shows its secret.
    /// </summary>
    /// <exception cref="DomainException">The URL is not allowed.</exception>
    /// <exception cref="ConcurrencyConflictException">Another request changed the endpoint at the same time.</exception>
    public async Task<SetWebhookEndpointResult> SetAsync(Guid merchantId, string url, CancellationToken cancellationToken)
    {
        var uri = urlPolicy.Check(url);
        var now = timeProvider.GetUtcNow();
        var endpoint = await endpoints.FindForUpdateAsync(merchantId, cancellationToken);
        var created = endpoint is null;
        if (endpoint is null)
        {
            endpoint = WebhookEndpoint.Create(merchantId, uri, now);
            endpoints.Add(endpoint);
        }
        else
        {
            endpoint.ChangeUrl(uri, now);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException exception)
        {
            // The merchant's first endpoint, created by two requests at once: one of them wins, as when
            // both change an existing endpoint (a version conflict).
            throw new ConcurrencyConflictException(exception);
        }

        return new(endpoint, created);
    }

    /// <summary>Stops the deliveries to the merchant. False when it had no endpoint.</summary>
    /// <exception cref="ConcurrencyConflictException">Another request changed the endpoint at the same time.</exception>
    public async Task<bool> DeleteAsync(Guid merchantId, CancellationToken cancellationToken)
    {
        var endpoint = await endpoints.FindForUpdateAsync(merchantId, cancellationToken);
        if (endpoint is null)
        {
            return false;
        }

        endpoints.Remove(endpoint);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <param name="Created">True for a new endpoint, whose secret the merchant has not seen yet.</param>
public sealed record SetWebhookEndpointResult(WebhookEndpoint Endpoint, bool Created);
