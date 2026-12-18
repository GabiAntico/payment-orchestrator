using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Application.Webhooks;

/// <summary>Sends payment events to the merchants' webhook endpoints (D-030).</summary>
public sealed partial class WebhookDeliveryService(
    IWebhookDeliveryRepository deliveries,
    IWebhookEndpointRepository endpoints,
    IWebhookSender sender,
    WebhookUrlPolicy urlPolicy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<WebhookDeliveryService> logger)
{
    /// <summary>
    /// How long an attempt holds its delivery. Well above the sender's timeout, so a running attempt is
    /// never taken by another worker; if the worker stops, the delivery is due again after it.
    /// </summary>
    public static readonly TimeSpan AttemptLease = TimeSpan.FromMinutes(2);

    // The same JSON as the API's answers: camelCase, enums by name.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    public Task<IReadOnlyList<DueWebhookDelivery>> FindDueAsync(
        DueWebhookDelivery? after, int batchSize, CancellationToken cancellationToken) =>
        deliveries.FindDueAsync(timeProvider.GetUtcNow(), after, batchSize, cancellationToken);

    /// <summary>The delivery of one of the merchant's events; null when it has none.</summary>
    public Task<WebhookEventDelivery?> FindAsync(Guid merchantId, Guid eventId, CancellationToken cancellationToken) =>
        deliveries.FindForMerchantAsync(merchantId, eventId, cancellationToken);

    /// <summary>The merchant's deliveries, newest first (D-031).</summary>
    public Task<IReadOnlyList<WebhookEventDelivery>> ListAsync(
        Guid merchantId, WebhookDeliveryStatus? status, Guid? afterEventId, int limit, CancellationToken cancellationToken) =>
        deliveries.ListForMerchantAsync(merchantId, status, afterEventId, limit, cancellationToken);

    /// <summary>
    /// Sends one of the merchant's events again, with a new set of attempts (D-031). Null when the event is
    /// not the merchant's or has no delivery.
    /// </summary>
    /// <exception cref="DomainException">The delivery is pending, or the merchant has no endpoint to send it to.</exception>
    /// <exception cref="ConcurrencyConflictException">A worker changed the delivery at the same time.</exception>
    public async Task<WebhookEventDelivery?> RedeliverAsync(Guid merchantId, Guid eventId, CancellationToken cancellationToken)
    {
        var found = await deliveries.FindForMerchantAsync(merchantId, eventId, cancellationToken);
        if (found is null)
        {
            return null;
        }

        if (await endpoints.FindAsync(merchantId, cancellationToken) is null)
        {
            throw new DomainException(
                DomainErrorCodes.NoWebhookEndpoint, "The merchant has no webhook endpoint: set one before redelivering.");
        }

        found.Delivery.Redeliver(timeProvider.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return found;
    }

    /// <summary>
    /// Makes one attempt of a due delivery. Delivered at least once: if the worker stops between the
    /// endpoint's answer and saving it, the delivery is sent again, with the same <c>webhook-id</c>.
    /// </summary>
    public async Task<WebhookDeliveryOutcome> DeliverAsync(DueWebhookDelivery due, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(due);
        var delivery = await deliveries.FindForUpdateAsync(due.Id, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (delivery is null || !delivery.IsDue(now))
        {
            return WebhookDeliveryOutcome.NotDue;
        }

        var endpoint = await endpoints.FindAsync(delivery.MerchantId, cancellationToken);
        if (endpoint is null)
        {
            delivery.Skip(now);
            return await TrySaveAsync(cancellationToken) ? WebhookDeliveryOutcome.Skipped : WebhookDeliveryOutcome.NotDue;
        }

        if (!delivery.TryStartAttempt(now, AttemptLease))
        {
            // Its attempts ran out while the last one never recorded its result: it is dead now.
            return await TrySaveAsync(cancellationToken) ? WebhookDeliveryOutcome.Failed : WebhookDeliveryOutcome.NotDue;
        }

        // The claim is saved before sending: another worker that read the same delivery loses on its
        // version, and does not send it too.
        if (!await TrySaveAsync(cancellationToken))
        {
            return WebhookDeliveryOutcome.NotDue;
        }

        var result = await SendAsync(endpoint, delivery.EventId, now, cancellationToken);
        var finishedAt = timeProvider.GetUtcNow();
        if (result.Succeeded)
        {
            delivery.Succeed(finishedAt, result.StatusCode!.Value);
        }
        else
        {
            delivery.Fail(finishedAt, result.StatusCode, result.Error ?? "The delivery failed.", Random.Shared.NextDouble());
            LogAttemptFailed(delivery.Id, delivery.Attempts, result.Error);
        }

        // A conflict here means someone else changed the delivery during the attempt: their change stands,
        // and this result is dropped.
        if (!await TrySaveAsync(cancellationToken))
        {
            return WebhookDeliveryOutcome.NotDue;
        }

        return delivery.Status switch
        {
            WebhookDeliveryStatus.Succeeded => WebhookDeliveryOutcome.Delivered,
            WebhookDeliveryStatus.Failed => WebhookDeliveryOutcome.Failed,
            _ => WebhookDeliveryOutcome.Retrying,
        };
    }

    private async Task<WebhookSendResult> SendAsync(
        WebhookEndpoint endpoint, Guid eventId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Uri url;
        try
        {
            // The rules may have changed since the URL was saved (D-029): check it again.
            url = urlPolicy.Check(endpoint.Url);
        }
        catch (DomainException exception)
        {
            return WebhookSendResult.NoAnswer(exception.Message);
        }

        WebhookRequest request;
        try
        {
            var paymentEvent = await deliveries.GetEventAsync(eventId, cancellationToken);
            var body = JsonSerializer.Serialize(PaymentEventPayload.From(paymentEvent), Json);
            var id = paymentEvent.Id.ToString();
            var timestamp = now.ToUnixTimeSeconds();
            request = new WebhookRequest(url, id, timestamp, body, WebhookSignature.Sign(endpoint.Secret, id, timestamp, body));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The attempt is already claimed: record it as failed, so the retry follows the schedule
            // instead of coming back with every lease and using up the attempts in minutes.
            LogPreparationFailed(exception, eventId);
            return WebhookSendResult.NoAnswer("The delivery could not be prepared.");
        }

        return await sender.SendAsync(request, cancellationToken);
    }

    // A conflict means another worker claimed the delivery first: it is that worker's now.
    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (ConcurrencyConflictException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook delivery {DeliveryId} failed on attempt {Attempt}: {Error}")]
    private partial void LogAttemptFailed(Guid deliveryId, int attempt, string? error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not prepare the webhook delivery of event {EventId}.")]
    private partial void LogPreparationFailed(Exception exception, Guid eventId);
}

public enum WebhookDeliveryOutcome
{
    /// <summary>Not due any more, or claimed by another worker first.</summary>
    NotDue = 1,

    Delivered,

    /// <summary>The attempt failed; another comes later.</summary>
    Retrying,

    /// <summary>The attempts ran out: the delivery is dead.</summary>
    Failed,

    /// <summary>The merchant has no webhook endpoint.</summary>
    Skipped,
}
