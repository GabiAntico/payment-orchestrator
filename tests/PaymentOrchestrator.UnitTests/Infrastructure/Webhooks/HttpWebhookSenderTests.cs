using System.Net;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Infrastructure.Webhooks;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Infrastructure.Webhooks;

public class HttpWebhookSenderTests
{
    private static readonly WebhookRequest Request =
        new(new Uri("https://hooks.example.com/payments"), "event-id", 1766059200, """{"type":"payment.authorized"}""", "v1,c2lnbmF0dXJl");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Posts_the_body_with_the_standard_webhooks_headers()
    {
        HttpRequestMessage? sent = null;
        string? body = null;
        using var sender = new HttpWebhookSender(new Handler(async request =>
        {
            sent = request;
            body = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }));

        var result = await sender.SendAsync(Request, CancellationToken);

        result.ShouldBe(new WebhookSendResult(true, 204, null));
        sent!.Method.ShouldBe(HttpMethod.Post);
        sent.RequestUri.ShouldBe(Request.Url);
        sent.Headers.GetValues("webhook-id").ShouldBe(["event-id"]);
        sent.Headers.GetValues("webhook-timestamp").ShouldBe(["1766059200"]);
        sent.Headers.GetValues("webhook-signature").ShouldBe(["v1,c2lnbmF0dXJl"]);
        sent.Content!.Headers.ContentType!.MediaType.ShouldBe("application/json");
        body.ShouldBe(Request.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.Found)]
    public async Task An_answer_other_than_2xx_is_a_failure(HttpStatusCode status)
    {
        using var sender = new HttpWebhookSender(new Handler(_ => Task.FromResult(new HttpResponseMessage(status))));

        var result = await sender.SendAsync(Request, CancellationToken);

        result.Succeeded.ShouldBeFalse();
        result.StatusCode.ShouldBe((int)status);
        result.Error.ShouldBe($"The endpoint answered {(int)status}.");
    }

    [Fact]
    public async Task No_answer_in_time_is_a_failure()
    {
        using var sender = new HttpWebhookSender(new Handler(_ => throw new TaskCanceledException("timeout")));

        var result = await sender.SendAsync(Request, CancellationToken);

        result.ShouldBe(WebhookSendResult.NoAnswer("No answer within 10 seconds."));
    }

    [Fact]
    public async Task A_host_on_a_private_network_is_never_connected_to()
    {
        // The real handler: localhost resolves to a loopback address, which the connection refuses.
        using var sender = new HttpWebhookSender(Options.Create(new WebhookOptions()));

        var result = await sender.SendAsync(Request with { Url = new Uri("http://localhost:9/hooks") }, CancellationToken);

        result.ShouldBe(WebhookSendResult.NoAnswer("The endpoint's host resolves to no public address."));
    }

    [Fact]
    public void Redirects_and_proxies_are_never_followed()
    {
        using var handler = WebhookConnections.CreateHandler(allowPrivateNetworks: false);

        handler.AllowAutoRedirect.ShouldBeFalse();
        handler.UseProxy.ShouldBeFalse();
        handler.ConnectCallback.ShouldNotBeNull();
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            answer(request);
    }
}
