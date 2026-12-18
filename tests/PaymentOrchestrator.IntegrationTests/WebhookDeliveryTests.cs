using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Api.Webhooks;
using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Domain.Webhooks;
using PaymentOrchestrator.Infrastructure.Persistence;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The job looks at every merchant's deliveries. The clock starts in 2020: after the expiry and resolution
// tests' payments (2001 to about 2015), whose merchants have no endpoint and are only skipped, and long
// before any other test's payments, so this job never sends theirs. Each test uses an endpoint of its own
// and only looks at what reached it.
public class WebhookDeliveryTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Start = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_event_is_delivered_signed_and_as_the_events_api_shows_it()
    {
        var time = new FakeTimeProvider(Start);
        var receiver = new Receiver();
        await using var api = WithClock(time, receiver);
        var client = await api.MerchantClientAsync();
        var (url, secret) = await SetEndpointAsync(client);
        var payment = await client.CapturedPaymentAsync();

        await RunJobAsync(api);

        var events = await client.GetFromJsonAsync<JsonArray>($"/api/v1/payments/{payment.Id}/events", CancellationToken);
        var received = receiver.To(url);
        received.Count.ShouldBe(2);
        foreach (var request in received)
        {
            var expected = events!.Single(node => node!["id"]!.GetValue<string>() == request.Id);
            JsonNode.DeepEquals(JsonNode.Parse(request.Body), expected).ShouldBeTrue(request.Body);
            request.Timestamp.ShouldBe(Start.ToUnixTimeSeconds());
            request.Signature.ShouldBe(ExpectedSignature(secret, request));
        }

        // Delivered: never sent again.
        time.Advance(TimeSpan.FromDays(2));
        await RunJobAsync(api);
        receiver.To(url).Count.ShouldBe(2);
        (await DeliveryAsync(api, received[0].Id)).Status.ShouldBe(WebhookDeliveryStatus.Succeeded);
    }

    [Fact]
    public async Task A_failing_endpoint_is_retried_on_the_schedule_until_the_delivery_is_dead()
    {
        var time = new FakeTimeProvider(Start.AddYears(1));
        var receiver = new Receiver(_ => WebhookSendResult.Answered(500));
        await using var api = WithClock(time, receiver);
        var client = await api.MerchantClientAsync();
        var (url, _) = await SetEndpointAsync(client);
        await client.CreatePaymentAsync();

        await RunJobAsync(api);
        var id = receiver.To(url).ShouldHaveSingleItem().Id;

        // Not before its delay.
        time.Advance(WebhookDelivery.RetryDelays[0] - TimeSpan.FromSeconds(1));
        await RunJobAsync(api);
        receiver.To(url).Count.ShouldBe(1);

        foreach (var delay in WebhookDelivery.RetryDelays)
        {
            (await DeliveryAsync(api, id)).Status.ShouldBe(WebhookDeliveryStatus.Pending);
            time.Advance(delay * 1.1);
            await RunJobAsync(api);
        }

        receiver.To(url).Count.ShouldBe(WebhookDelivery.MaxAttempts);
        receiver.To(url).ShouldAllBe(request => request.Id == id);
        var dead = await DeliveryAsync(api, id);
        dead.Status.ShouldBe(WebhookDeliveryStatus.Failed);
        dead.Attempts.ShouldBe(WebhookDelivery.MaxAttempts);
        dead.LastResponseStatus.ShouldBe(500);
        dead.LastError.ShouldBe("The endpoint answered 500.");

        time.Advance(TimeSpan.FromDays(7));
        await RunJobAsync(api);
        receiver.To(url).Count.ShouldBe(WebhookDelivery.MaxAttempts);
    }

    [Fact]
    public async Task An_endpoint_that_comes_back_gets_the_delivery_on_a_later_attempt()
    {
        var time = new FakeTimeProvider(Start.AddYears(2));
        var answers = new ConcurrentQueue<WebhookSendResult>([WebhookSendResult.NoAnswer("No answer within 10 seconds.")]);
        var receiver = new Receiver(_ => answers.TryDequeue(out var answer) ? answer : WebhookSendResult.Answered(200));
        await using var api = WithClock(time, receiver);
        var client = await api.MerchantClientAsync();
        var (url, _) = await SetEndpointAsync(client);
        await client.CreatePaymentAsync();

        await RunJobAsync(api);
        var id = receiver.To(url).ShouldHaveSingleItem().Id;
        (await DeliveryAsync(api, id)).LastError.ShouldBe("No answer within 10 seconds.");

        time.Advance(WebhookDelivery.RetryDelays[0] * 1.1);
        await RunJobAsync(api);

        var delivered = await DeliveryAsync(api, id);
        delivered.Status.ShouldBe(WebhookDeliveryStatus.Succeeded);
        delivered.Attempts.ShouldBe(2);
        delivered.DeliveredAt.ShouldBe(time.GetUtcNow());
        delivered.LastError.ShouldBeNull();
    }

    [Fact]
    public async Task The_events_of_a_merchant_without_an_endpoint_are_skipped()
    {
        var time = new FakeTimeProvider(Start.AddYears(3));
        var receiver = new Receiver();
        await using var api = WithClock(time, receiver);
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        await RunJobAsync(api);
        var eventId = (await client.GetFromJsonAsync<JsonArray>($"/api/v1/payments/{payment.Id}/events", CancellationToken))!
            .Single()!["id"]!.GetValue<string>();
        (await DeliveryAsync(api, eventId)).Status.ShouldBe(WebhookDeliveryStatus.Skipped);

        // An endpoint set later receives the events from then on, not the ones already skipped.
        var (url, _) = await SetEndpointAsync(client);
        time.Advance(TimeSpan.FromMinutes(1));
        await RunJobAsync(api);
        receiver.To(url).ShouldBeEmpty();
    }

    [Fact]
    public async Task Two_workers_at_once_send_each_event_once()
    {
        var time = new FakeTimeProvider(Start.AddYears(4));

        // Slow answers keep both workers busy with the same page.
        var receiver = new Receiver(_ =>
        {
            Thread.Sleep(50);
            return WebhookSendResult.Answered(200);
        });
        await using var api = WithClock(time, receiver);
        var client = await api.MerchantClientAsync();
        var (url, _) = await SetEndpointAsync(client);
        for (var i = 0; i < 12; i++)
        {
            await client.CreatePaymentAsync();
        }

        await Task.WhenAll(RunJobAsync(api), RunJobAsync(api));

        var received = receiver.To(url);
        received.Count.ShouldBe(12);
        received.Select(request => request.Id).Distinct().Count().ShouldBe(12);
    }

    [Fact]
    public async Task A_delivery_that_cannot_be_prepared_is_retried_on_the_schedule()
    {
        var time = new FakeTimeProvider(Start.AddYears(5));
        var receiver = new Receiver();
        await using var api = WithClock(time, receiver);
        var client = await api.MerchantClientAsync();
        var (url, _) = await SetEndpointAsync(client);
        var payment = await client.CreatePaymentAsync();

        // A secret that cannot sign: the attempt fails before anything is sent.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<WebhookEndpoint>()
                .Where(endpoint => endpoint.Url == url.AbsoluteUri)
                .ExecuteUpdateAsync(setters => setters.SetProperty(endpoint => endpoint.Secret, "not a secret"), CancellationToken);
        }

        await RunJobAsync(api);

        var eventId = (await client.GetFromJsonAsync<JsonArray>($"/api/v1/payments/{payment.Id}/events", CancellationToken))!
            .Single()!["id"]!.GetValue<string>();
        var failed = await DeliveryAsync(api, eventId);
        receiver.To(url).ShouldBeEmpty();
        failed.Status.ShouldBe(WebhookDeliveryStatus.Pending);
        failed.Attempts.ShouldBe(1);
        failed.LastError.ShouldBe("The delivery could not be prepared.");
        // Due after the first retry delay, not when the 2-minute lease ends.
        failed.NextAttemptAt.ShouldBeGreaterThanOrEqualTo(time.GetUtcNow() + WebhookDelivery.RetryDelays[0]);
        failed.NextAttemptAt.ShouldBeLessThanOrEqualTo(time.GetUtcNow() + (WebhookDelivery.RetryDelays[0] * 1.1));
    }

    private WebApplicationFactory<Program> WithClock(FakeTimeProvider time, Receiver receiver) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(time);
            services.AddSingleton<IWebhookSender>(receiver);
        }));

    private static async Task<(Uri Url, string Secret)> SetEndpointAsync(HttpClient client)
    {
        var url = new Uri($"https://hooks-{Guid.NewGuid():N}.example.com/payments");
        var response = await client.PutAsJsonAsync("/api/v1/webhook-endpoint", new SetWebhookEndpointRequest(url.AbsoluteUri), PaymentApi.Json, CancellationToken);
        var endpoint = await response.ReadAsync<WebhookEndpointResponse>();
        return (url, endpoint.Secret!);
    }

    // Computed here, as a receiver would, and not with the code under test.
    private static string ExpectedSignature(string secret, WebhookRequest request)
    {
        var key = Convert.FromBase64String(secret[WebhookEndpoint.SecretPrefix.Length..]);
        var hash = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{request.Id}.{request.Timestamp}.{request.Body}"));
        return "v1," + Convert.ToBase64String(hash);
    }

    private static Task<int> RunJobAsync(WebApplicationFactory<Program> api) =>
        api.Services.GetRequiredService<WebhookDeliveryJob>().RunOnceAsync(CancellationToken);

    private static async Task<WebhookDelivery> DeliveryAsync(WebApplicationFactory<Program> api, string eventId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<WebhookDelivery>()
            .AsNoTracking()
            .SingleAsync(delivery => delivery.EventId == Guid.Parse(eventId), CancellationToken);
    }

    // Stands in for the merchants' endpoints: records what reaches each URL.
    private sealed class Receiver(Func<WebhookRequest, WebhookSendResult>? answer = null) : IWebhookSender
    {
        private readonly ConcurrentQueue<WebhookRequest> requests = new();

        public List<WebhookRequest> To(Uri url) => [.. requests.Where(request => request.Url == url)];

        public Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken)
        {
            requests.Enqueue(request);
            return Task.FromResult(answer?.Invoke(request) ?? WebhookSendResult.Answered(204));
        }
    }
}
