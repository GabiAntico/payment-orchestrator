using System.Text;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Webhooks;

namespace PaymentOrchestrator.Infrastructure.Webhooks;

/// <summary>Posts deliveries with the Standard Webhooks headers (D-030).</summary>
internal sealed class HttpWebhookSender : IWebhookSender, IDisposable
{
    /// <summary>How long an endpoint has to answer. Receivers should answer at once and do their work later.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient client;

    public HttpWebhookSender(IOptions<WebhookOptions> options)
        : this(WebhookConnections.CreateHandler(options.Value.AllowPrivateNetworks))
    {
    }

    internal HttpWebhookSender(HttpMessageHandler handler)
    {
        client = new HttpClient(handler) { Timeout = Timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PaymentOrchestrator-Webhooks/1.0");
    }

    public async Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var message = new HttpRequestMessage(HttpMethod.Post, request.Url)
        {
            Content = new StringContent(request.Body, Encoding.UTF8, "application/json"),
        };
        message.Headers.Add("webhook-id", request.Id);
        message.Headers.Add("webhook-timestamp", request.Timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        message.Headers.Add("webhook-signature", request.Signature);

        try
        {
            // Only the status matters: the body is never read.
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return WebhookSendResult.Answered((int)response.StatusCode);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return WebhookSendResult.NoAnswer($"No answer within {Timeout.TotalSeconds:0} seconds.");
        }
        catch (HttpRequestException exception) when (exception.InnerException is WebhookAddressRefusedException refused)
        {
            return WebhookSendResult.NoAnswer(refused.Message);
        }
        catch (HttpRequestException exception)
        {
            // The kind of failure, not the exception's text: the merchant will see it (plan PR 11d).
            return WebhookSendResult.NoAnswer($"The request failed: {exception.HttpRequestError}.");
        }
    }

    public void Dispose() => client.Dispose();
}
