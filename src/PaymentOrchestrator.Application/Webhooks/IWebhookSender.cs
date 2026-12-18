namespace PaymentOrchestrator.Application.Webhooks;

/// <summary>Posts a signed delivery to a merchant's endpoint.</summary>
public interface IWebhookSender
{
    /// <summary>Never throws for the endpoint's failures (an error status, a timeout, a refused address): it returns them.</summary>
    Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken);
}

/// <param name="Id">The <c>webhook-id</c> header: the event's id, the same on every attempt, so the receiver can drop repeats.</param>
/// <param name="Timestamp">The <c>webhook-timestamp</c> header, in Unix seconds.</param>
/// <param name="Signature">The <c>webhook-signature</c> header (<see cref="WebhookSignature"/>).</param>
public sealed record WebhookRequest(Uri Url, string Id, long Timestamp, string Body, string Signature);

/// <param name="StatusCode">Null when no answer came: a timeout, or a connection refused or not allowed.</param>
public sealed record WebhookSendResult(bool Succeeded, int? StatusCode, string? Error)
{
    public static WebhookSendResult Answered(int statusCode) =>
        new(statusCode is >= 200 and < 300, statusCode, statusCode is >= 200 and < 300 ? null : $"The endpoint answered {statusCode}.");

    public static WebhookSendResult NoAnswer(string error) => new(false, null, error);
}
