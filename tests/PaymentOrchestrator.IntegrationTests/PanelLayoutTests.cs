using System.Net;
using System.Text.RegularExpressions;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The panel's shell and visual system (D-047): what every page shares.
public sealed partial class PanelLayoutTests : IAsyncDisposable
{
    private readonly ApiFactory api;
    private readonly PanelFactory panel;

    public PanelLayoutTests(ApiFactory api)
    {
        this.api = api;
        panel = new PanelFactory(api);
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => panel.DisposeAsync();

    [Fact]
    public async Task The_sidebar_marks_the_current_page_also_for_screen_readers()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var payment = await merchant.CreatePaymentAsync();

        CurrentLinks(await browser.ReadPageAsync("/")).ShouldBe([""]);
        CurrentLinks(await browser.ReadPageAsync("/routing")).ShouldBe(["routing"]);
        CurrentLinks(await browser.ReadPageAsync("/metrics")).ShouldBe(["metrics"]);
        CurrentLinks(await browser.ReadPageAsync("/webhooks")).ShouldBe(["webhooks"]);

        // A payment's details belong to the payments.
        CurrentLinks(await browser.ReadPageAsync($"/payments/{payment.Id}")).ShouldBe(["payments"]);
    }

    [Fact]
    public async Task A_status_is_a_badge_colored_by_what_it_means()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        await merchant.CreatePaymentAsync();

        var list = await browser.ReadPageAsync("/payments");

        list.ShouldContain("<span class=\"badge tone-info\">Authorized</span>");
    }

    [Fact]
    public async Task Every_page_can_skip_to_its_content_and_signed_out_pages_link_only_to_the_account()
    {
        var page = await panel.Browser().ReadPageAsync("/sign-in");

        page.ShouldContain("href=\"#content\"");
        page.ShouldContain("id=\"content\"");
        page.ShouldNotContain("href=\"payments\"");
        page.ShouldNotContain("href=\"routing\"");
    }

    [Fact]
    public async Task The_stylesheet_follows_the_system_theme()
    {
        var response = await panel.Browser().GetAsync("/app.css", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var css = await response.Content.ReadAsStringAsync(CancellationToken);
        css.ShouldContain("color-scheme: light dark;");
        css.ShouldContain("@media (prefers-color-scheme: dark)");
    }

    private static string[] CurrentLinks(string html) =>
        [.. CurrentLink().Matches(html).Select(match => match.Groups["href"].Value)];

    [GeneratedRegex("""<a href="(?<href>[^"]*)"[^>]*\saria-current="page"[^>]*>""")]
    private static partial Regex CurrentLink();
}
