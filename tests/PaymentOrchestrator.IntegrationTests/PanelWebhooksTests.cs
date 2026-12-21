using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Api.Webhooks;
using PaymentOrchestrator.Domain.Webhooks;
using PaymentOrchestrator.Infrastructure.Persistence;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The webhook page of the panel: the endpoint, its secret shown once, and the deliveries (D-052). The page has
// three forms, so each submit names its own (_handler), as the browser sends the one the button belongs to.
public sealed partial class PanelWebhooksTests : IAsyncDisposable
{
    private readonly ApiFactory api;
    private readonly PanelFactory panel;

    public PanelWebhooksTests(ApiFactory api)
    {
        this.api = api;
        panel = new PanelFactory(api);
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => panel.DisposeAsync();

    [Fact]
    public async Task Setting_the_endpoint_shows_its_secret_once()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        (await browser.ReadPageAsync("/webhooks")).ShouldContain("No endpoint: payment events are not delivered anywhere.");
        var url = NewUrl();

        var created = await SetEndpointAsync(browser, url);

        // Shown in the answer itself: a redirect would lose it.
        created.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = await created.Content.ReadAsStringAsync(CancellationToken);
        var secret = Secret().Match(html).Groups["secret"].Value;
        secret.ShouldStartWith(WebhookEndpoint.SecretPrefix);
        created.CacheControl()!.NoStore.ShouldBeTrue();
        (await merchant.GetFromJsonAsync<WebhookEndpointResponse>("/api/v1/webhook-endpoint", PaymentApi.Json, CancellationToken))!
            .Url.ShouldBe(url);

        var later = await browser.ReadPageAsync("/webhooks");
        later.ShouldContain($"<code id=\"webhook-url\">{url}</code>");
        later.ShouldNotContain(secret);
        later.ShouldNotContain("id=\"webhook-secret\"");
    }

    [Fact]
    public async Task Changing_the_url_keeps_the_secret_and_a_reload_sends_nothing_again()
    {
        var (browser, _) = await panel.SignedUpAsync(api);
        await SetEndpointAsync(browser, NewUrl());
        var other = NewUrl();

        var changed = await SetEndpointAsync(browser, other);

        changed.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        changed.RedirectTarget().ShouldBe("/webhooks?saved=true");
        var html = await browser.ReadPageAsync("/webhooks?saved=true");
        html.ShouldContain("Endpoint saved. Its secret stays the same.");
        html.ShouldContain($"<code id=\"webhook-url\">{other}</code>");
        html.ShouldNotContain("id=\"webhook-secret\"");
    }

    [Theory]
    [InlineData("https://localhost/payments", "addresses on private networks, such as localhost, are refused")]
    [InlineData("not a url", "Enter a whole URL")]
    [InlineData("ftp://hooks.example.com/payments", "Enter a whole URL")]
    public async Task A_refused_url_says_why_and_sets_nothing(string url, string message)
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);

        var refused = await SetEndpointAsync(browser, url);

        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await refused.Content.ReadAsStringAsync(CancellationToken)).ShouldContain(message);
        (await merchant.GetAsync("/api/v1/webhook-endpoint", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Removing_the_endpoint_needs_the_box_ticked()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        await SetEndpointAsync(browser, NewUrl());

        var unconfirmed = await browser.SubmitAsync("/webhooks", new Dictionary<string, string> { ["_handler"] = "remove-endpoint" });
        (await unconfirmed.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("Tick the box to confirm");
        (await merchant.GetAsync("/api/v1/webhook-endpoint", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var removed = await browser.SubmitAsync(
            "/webhooks", new Dictionary<string, string> { ["_handler"] = "remove-endpoint", ["Removal.Confirmed"] = "true" });

        removed.RedirectTarget().ShouldBe("/webhooks?removed=true");
        (await merchant.GetAsync("/api/v1/webhook-endpoint", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await browser.ReadPageAsync("/webhooks?removed=true")).ShouldContain("Endpoint removed");

        // From a tab opened before: the endpoint is already gone, and the page says so instead of failing.
        var again = await browser.SubmitAsync(
            "/webhooks", new Dictionary<string, string> { ["_handler"] = "remove-endpoint", ["Removal.Confirmed"] = "true" });
        again.RedirectTarget().ShouldBe("/webhooks?removed=true");
    }

    [Fact]
    public async Task Deliveries_are_listed_and_one_that_is_done_can_be_sent_again()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        (await merchant.PutAsJsonAsync("/api/v1/webhook-endpoint", new SetWebhookEndpointRequest(NewUrl()), PaymentApi.Json, CancellationToken))
            .EnsureSuccessStatusCode();
        var payment = await merchant.CapturedPaymentAsync();

        var html = WebUtility.HtmlDecode(await browser.ReadPageAsync("/webhooks"));

        var events = EventIds(html);
        events.Length.ShouldBe(2);   // Authorized, then captured.
        html.ShouldContain("<code>payment.captured</code>");
        html.ShouldContain($"<a href=\"payments/{payment.Id}\">");
        html.ShouldNotContain("Send again");   // Both are pending: they go out on their own.

        // Still pending: the API refuses to send it twice at once.
        var pending = await RedeliverAsync(browser, events[0]);
        (await pending.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("This event is still being delivered");

        await DeliveredAsync(events[0]);
        var done = WebUtility.HtmlDecode(await browser.ReadPageAsync("/webhooks?status=Succeeded"));
        EventIds(done).ShouldBe([events[0]]);
        done.ShouldContain("HTTP 204");
        done.ShouldContain($"name=\"EventId\" value=\"{events[0]}\"");

        var redelivered = await RedeliverAsync(browser, events[0], "/webhooks?status=Succeeded");

        redelivered.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        redelivered.RedirectTarget().ShouldBe($"/webhooks?status=Succeeded&redelivered={events[0]}");
        EventIds(await browser.ReadPageAsync("/webhooks?status=Pending")).ShouldBe(events, ignoreOrder: true);
    }

    [Fact]
    public async Task Another_merchants_event_cannot_be_sent_again()
    {
        var (_, someone) = await panel.SignedUpAsync(api);
        (await someone.PutAsJsonAsync("/api/v1/webhook-endpoint", new SetWebhookEndpointRequest(NewUrl()), PaymentApi.Json, CancellationToken))
            .EnsureSuccessStatusCode();
        await someone.CapturedPaymentAsync();
        var (browser, _) = await panel.SignedUpAsync(api);
        var theirs = await LatestEventOfAsync(someone);
        await DeliveredAsync(theirs);

        var refused = await RedeliverAsync(browser, theirs);

        (await refused.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("That event does not exist.");
        (await browser.ReadPageAsync("/webhooks")).ShouldContain("No events yet");
    }

    [Fact]
    public async Task Only_a_signed_in_person_sees_the_webhooks()
    {
        var anonymous = await panel.Browser().GetAsync("/webhooks", CancellationToken);

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        anonymous.RedirectTarget().ShouldStartWith("/sign-in");
    }

    private static string NewUrl() => $"https://hooks-{Guid.NewGuid():N}.example.com/payments";

    private static Task<HttpResponseMessage> SetEndpointAsync(HttpClient browser, string url) =>
        browser.SubmitAsync("/webhooks", new Dictionary<string, string> { ["_handler"] = "endpoint", ["Input.Url"] = url });

    private static Task<HttpResponseMessage> RedeliverAsync(HttpClient browser, Guid eventId, string path = "/webhooks") =>
        browser.SubmitAsync(path, new Dictionary<string, string> { ["_handler"] = "redeliver", ["EventId"] = eventId.ToString() });

    private static async Task<Guid> LatestEventOfAsync(HttpClient merchant) =>
        (await merchant.GetFromJsonAsync<WebhookEventDeliveryPage>("/api/v1/webhook-events?limit=1", PaymentApi.Json, CancellationToken))!
            .Items.ShouldHaveSingleItem().EventId;

    // What the delivery job does when the endpoint answers 204; the job itself is off in these tests.
    private async Task DeliveredAsync(Guid eventId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>();
        var delivery = await db.Set<WebhookDelivery>().SingleAsync(found => found.EventId == eventId, CancellationToken);
        var now = DateTimeOffset.UtcNow.AddMinutes(1);
        delivery.TryStartAttempt(now, TimeSpan.FromMinutes(1)).ShouldBeTrue();
        delivery.Succeed(now, 204);
        await db.SaveChangesAsync(CancellationToken);
    }

    private static Guid[] EventIds(string html) => [.. EventRow().Matches(html).Select(match => Guid.Parse(match.Groups["id"].Value))];

    [GeneratedRegex("<code id=\"webhook-secret\">(?<secret>[^<]+)</code>")]
    private static partial Regex Secret();

    [GeneratedRegex("<tr data-event-id=\"(?<id>[0-9a-f-]{36})\"")]
    private static partial Regex EventRow();
}
