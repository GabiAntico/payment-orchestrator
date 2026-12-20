using System.Collections.Concurrent;
using System.Net;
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
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Webhooks;
using PaymentOrchestrator.Infrastructure.Persistence;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The job looks at every merchant's deliveries. The clock starts in 2020: after the expiry and resolution
// tests' payments (2001 to about 2015), whose merchants have no endpoint and are only skipped, and before
// any other test's payments (the real clock), so this job never sends theirs. The last tests run in early
// 2026, still before them. Each test uses an endpoint of its own and only looks at what reached it.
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

    [Fact]
    public async Task A_dead_delivery_is_sent_again_when_the_merchant_asks()
    {
        var time = new FakeTimeProvider(Start.AddYears(6));
        var endpointUp = false;
        var receiver = new Receiver(_ => WebhookSendResult.Answered(Volatile.Read(ref endpointUp) ? 200 : 503));
        await using var api = WithClock(time, receiver);
        var client = await api.MerchantClientAsync();
        var (url, _) = await SetEndpointAsync(client);
        await client.CreatePaymentAsync();
        await RunJobAsync(api);
        var eventId = receiver.To(url).ShouldHaveSingleItem().Id;
        foreach (var delay in WebhookDelivery.RetryDelays)
        {
            time.Advance(delay * 1.1);
            await RunJobAsync(api);
        }

        var dead = await GetDeliveryAsync(client, eventId);
        dead.Status.ShouldBe(WebhookDeliveryStatus.Failed);
        dead.Attempts.ShouldBe(WebhookDelivery.MaxAttempts);
        dead.NextAttemptAt.ShouldBeNull();
        dead.LastResponseStatus.ShouldBe(503);

        // The merchant fixed its endpoint, found the dead delivery and asks for it again.
        Volatile.Write(ref endpointUp, true);
        (await ListAsync(client, "?status=Failed")).Items.ShouldHaveSingleItem().EventId.ToString().ShouldBe(eventId);
        var redelivered = await RedeliverAsync(client, Guid.Parse(eventId));
        redelivered.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var pending = await redelivered.ReadAsync<WebhookEventDeliveryResponse>();
        pending.Status.ShouldBe(WebhookDeliveryStatus.Pending);
        pending.Attempts.ShouldBe(0);
        pending.NextAttemptAt.ShouldBe(time.GetUtcNow());

        await RunJobAsync(api);

        var delivered = await GetDeliveryAsync(client, eventId);
        delivered.Status.ShouldBe(WebhookDeliveryStatus.Succeeded);
        delivered.Attempts.ShouldBe(1);
        receiver.To(url).Count.ShouldBe(WebhookDelivery.MaxAttempts + 1);
        receiver.To(url).ShouldAllBe(request => request.Id == eventId);
    }

    [Fact]
    public async Task A_delivery_is_redelivered_only_when_it_is_not_pending_and_there_is_an_endpoint()
    {
        var time = new FakeTimeProvider(Start.AddYears(6).AddMonths(1));
        var receiver = new Receiver();
        await using var api = WithClock(time, receiver);
        var client = await api.MerchantClientAsync();
        var (url, _) = await SetEndpointAsync(client);
        await client.CreatePaymentAsync();
        var eventId = (await ListAsync(client, string.Empty)).Items.ShouldHaveSingleItem().EventId;

        // Pending: it goes out anyway.
        await (await RedeliverAsync(client, eventId)).ShouldBeProblemAsync(HttpStatusCode.Conflict, DomainErrorCodes.WebhookDeliveryPending);

        // Delivered, but lost on the merchant's side: it can ask for it again.
        await RunJobAsync(api);
        (await RedeliverAsync(client, eventId)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        await RunJobAsync(api);
        receiver.To(url).Count.ShouldBe(2);

        // No endpoint: nowhere to send it.
        (await client.DeleteAsync("/api/v1/webhook-endpoint", CancellationToken)).EnsureSuccessStatusCode();
        await (await RedeliverAsync(client, eventId)).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, DomainErrorCodes.NoWebhookEndpoint);
        (await GetDeliveryAsync(client, eventId.ToString())).Status.ShouldBe(WebhookDeliveryStatus.Succeeded);
    }

    [Fact]
    public async Task The_deliveries_are_listed_newest_first_a_page_at_a_time()
    {
        var time = new FakeTimeProvider(Start.AddYears(6).AddMonths(2));
        await using var api = WithClock(time, new Receiver());
        var client = await api.MerchantClientAsync();
        await SetEndpointAsync(client);
        var payments = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            payments.Add((await client.CreatePaymentAsync()).Id);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        await RunJobAsync(api);

        var first = await ListAsync(client, "?status=Succeeded&limit=2");
        first.Items.Select(item => item.PaymentId).ShouldBe([payments[2], payments[1]]);
        first.NextAfter.ShouldBe(first.Items[^1].EventId);
        var second = await ListAsync(client, $"?status=Succeeded&limit=2&after={first.NextAfter}");
        second.Items.ShouldHaveSingleItem().PaymentId.ShouldBe(payments[0]);
        second.NextAfter.ShouldBeNull();
        (await ListAsync(client, "?status=Failed")).Items.ShouldBeEmpty();
        (await client.GetAsync("/api/v1/webhook-events?limit=0", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetAsync($"/api/v1/webhook-events?limit={WebhookEventsController.MaxPageSize + 1}", CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_merchant_sees_and_redelivers_only_its_own_events()
    {
        var time = new FakeTimeProvider(Start.AddYears(6).AddMonths(3));
        await using var api = WithClock(time, new Receiver());
        var owner = await api.MerchantClientAsync();
        await SetEndpointAsync(owner);
        await owner.CreatePaymentAsync();
        await RunJobAsync(api);
        var eventId = (await ListAsync(owner, string.Empty)).Items.ShouldHaveSingleItem().EventId;
        var other = await api.MerchantClientAsync();
        await SetEndpointAsync(other);

        (await other.GetAsync($"/api/v1/webhook-events/{eventId}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await RedeliverAsync(other, eventId)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ListAsync(other, string.Empty)).Items.ShouldBeEmpty();
        (await ListAsync(other, $"?after={eventId}")).Items.ShouldBeEmpty();
        (await GetDeliveryAsync(owner, eventId.ToString())).Status.ShouldBe(WebhookDeliveryStatus.Succeeded);
    }

    [Fact]
    public async Task A_pending_delivery_is_refused_as_pending_even_without_an_endpoint()
    {
        var time = new FakeTimeProvider(Start.AddYears(6).AddMonths(4));
        await using var api = WithClock(time, new Receiver());
        var client = await api.MerchantClientAsync();
        await SetEndpointAsync(client);
        await client.CreatePaymentAsync();
        var eventId = (await ListAsync(client, string.Empty)).Items.ShouldHaveSingleItem().EventId;
        (await client.DeleteAsync("/api/v1/webhook-endpoint", CancellationToken)).EnsureSuccessStatusCode();

        await (await RedeliverAsync(client, eventId)).ShouldBeProblemAsync(HttpStatusCode.Conflict, DomainErrorCodes.WebhookDeliveryPending);
    }

    [Fact]
    public async Task A_redelivery_that_races_a_worker_is_a_conflict()
    {
        var time = new FakeTimeProvider(Start.AddYears(6).AddMonths(5));
        await using var api = WithClock(time, new Receiver(), services =>
        {
            var original = services.Last(service => service.ServiceType == typeof(IWebhookDeliveryRepository));
            services.Remove(original);
            services.AddScoped<IWebhookDeliveryRepository>(provider => new ChangedAfterRead(
                (IWebhookDeliveryRepository)ActivatorUtilities.CreateInstance(provider, original.ImplementationType!),
                provider.GetRequiredService<IServiceScopeFactory>()));
        });
        var client = await api.MerchantClientAsync();
        await SetEndpointAsync(client);
        await client.CreatePaymentAsync();
        await RunJobAsync(api);
        var eventId = (await ListAsync(client, string.Empty)).Items.ShouldHaveSingleItem().EventId;

        await (await RedeliverAsync(client, eventId)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "concurrency_conflict");

        (await GetDeliveryAsync(client, eventId.ToString())).Status.ShouldBe(WebhookDeliveryStatus.Succeeded);
    }

    private static async Task<WebhookEventDeliveryResponse> GetDeliveryAsync(HttpClient client, string eventId) =>
        await (await client.GetAsync($"/api/v1/webhook-events/{eventId}", CancellationToken)).ReadAsync<WebhookEventDeliveryResponse>();

    private static async Task<WebhookEventDeliveryPage> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<WebhookEventDeliveryPage>($"/api/v1/webhook-events{query}", PaymentApi.Json, CancellationToken))!;

    private static Task<HttpResponseMessage> RedeliverAsync(HttpClient client, Guid eventId) =>
        client.PostAsync($"/api/v1/webhook-events/{eventId}/redeliver", null, CancellationToken);

    private WebApplicationFactory<Program> WithClock(
        FakeTimeProvider time, Receiver receiver, Action<IServiceCollection>? configure = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(time);
            services.AddSingleton<IWebhookSender>(receiver);
            configure?.Invoke(services);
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

    // A worker claims the delivery right after the request read it: the request's save must lose.
    private sealed class ChangedAfterRead(IWebhookDeliveryRepository inner, IServiceScopeFactory scopes) : IWebhookDeliveryRepository
    {
        public Task<IReadOnlyList<DueWebhookDelivery>> FindDueAsync(
            DateTimeOffset now, DueWebhookDelivery? after, int batchSize, CancellationToken cancellationToken) =>
            inner.FindDueAsync(now, after, batchSize, cancellationToken);

        public Task<WebhookDelivery?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
            inner.FindForUpdateAsync(id, cancellationToken);

        public Task<PaymentEvent> GetEventAsync(Guid eventId, CancellationToken cancellationToken) =>
            inner.GetEventAsync(eventId, cancellationToken);

        public async Task<WebhookEventDelivery?> FindForMerchantAsync(Guid merchantId, Guid eventId, CancellationToken cancellationToken)
        {
            var found = await inner.FindForMerchantAsync(merchantId, eventId, cancellationToken);
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<WebhookDelivery>()
                .Where(delivery => delivery.EventId == eventId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(delivery => EF.Property<int>(delivery, "Version"), delivery => EF.Property<int>(delivery, "Version") + 1),
                    cancellationToken);
            return found;
        }

        public Task<IReadOnlyList<WebhookEventDelivery>> ListForMerchantAsync(
            Guid merchantId, WebhookDeliveryStatus? status, Guid? afterEventId, int limit, CancellationToken cancellationToken) =>
            inner.ListForMerchantAsync(merchantId, status, afterEventId, limit, cancellationToken);
    }
}
