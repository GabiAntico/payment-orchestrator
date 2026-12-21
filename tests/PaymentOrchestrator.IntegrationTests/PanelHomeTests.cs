using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The panel's home page: the overview of the last 7 days (D-048). It counts payments by their day of creation, so
// the tests set the clock: 2041, a year no other test class uses.
public sealed class PanelHomeTests(ApiFactory factory)
{
    [Fact]
    public async Task The_overview_shows_the_totals_what_needs_attention_and_the_latest_payments()
    {
        await using var api = WithClock(new DateTimeOffset(2041, 1, 10, 12, 0, 0, TimeSpan.Zero));
        await using var panel = new PanelFactory(api);
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var captured = await merchant.CapturedPaymentAsync();
        var held = await merchant.CreatePaymentAsync();
        var declined = await merchant.CreatePaymentAsync(SimulatedProcessor.DeclinedInsufficientFunds);

        var html = WebUtility.HtmlDecode(await browser.ReadPageAsync("/"));

        html.ShouldContain("2041-01-04 to 2041-01-10");
        Tile(html, "Payments").ShouldBe(["3"]);
        Tile(html, "Approval rate").ShouldBe(["66.7 %"]);   // 2 of the 3 the issuer answered.
        Tile(html, "Collected").ShouldBe(["10.50 USD"]);
        Tile(html, "Held").ShouldBe(["10.50 USD"]);
        Tile(html, "Discrepancies").ShouldBe(["0"]);
        html.ShouldContain("1 to capture or void");
        html.ShouldContain("href=\"payments?status=Authorized&from=2041-01-04&to=2041-01-10\"");
        html.ShouldContain("href=\"payments?status=Declined&from=2041-01-04&to=2041-01-10\"");
        PanelPages.PaymentIds(html).ShouldBe([declined.Id, held.Id, captured.Id], ignoreOrder: true);  // Created at the same instant.
    }

    [Fact]
    public async Task A_new_merchant_sees_zeros_and_how_to_start()
    {
        await using var panel = new PanelFactory(factory);
        var (browser, _) = await panel.SignedUpAsync(factory);

        var html = WebUtility.HtmlDecode(await browser.ReadPageAsync("/"));

        Tile(html, "Payments").ShouldBe(["0"]);
        Tile(html, "Approval rate").ShouldBe(["—"]);
        Tile(html, "Collected").ShouldBe(["—"]);
        html.ShouldContain("Nothing needs your attention.");
        html.ShouldContain("No payments yet.");
        html.ShouldNotContain("By status");
    }

    [Fact]
    public async Task The_overview_needs_a_signed_in_person()
    {
        await using var panel = new PanelFactory(factory);

        var response = await panel.Browser().GetAsync("/", TestContext.Current.CancellationToken);

        response.RedirectTarget().ShouldBe("/sign-in?ReturnUrl=%2F");
    }

    // The tile's figures: one, or one per currency.
    private static string[] Tile(string html, string label)
    {
        var start = html.IndexOf($"<dt>{label}</dt>", StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0, $"No tile named {label}.");
        var end = html.IndexOf("</div>", start, StringComparison.Ordinal);
        return [.. System.Text.RegularExpressions.Regex.Matches(html[start..end], "<dd class=\"tile-value\">(?<value>[^<]*)</dd>")
            .Select(match => match.Groups["value"].Value)];
    }

    private WebApplicationFactory<Program> WithClock(DateTimeOffset now) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(new FakeTimeProvider(now))));
}
