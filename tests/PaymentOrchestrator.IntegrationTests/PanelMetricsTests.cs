using System.Net;
using System.Text.RegularExpressions;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The processor metrics in the panel (D-042).
public sealed partial class PanelMetricsTests : IAsyncDisposable
{
    private readonly ApiFactory api;
    private readonly PanelFactory panel;

    public PanelMetricsTests(ApiFactory api)
    {
        this.api = api;
        panel = new PanelFactory(api);
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => panel.DisposeAsync();

    [Fact]
    public async Task The_page_shows_each_processor_over_the_last_seven_days()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        await merchant.CreatePaymentAsync();                         // alpha approves.
        await merchant.CreatePaymentAsync("tok_alpha_unavailable");  // alpha is down: charlie takes it over.

        var html = WebUtility.HtmlDecode(await browser.ReadPageAsync("/metrics"));

        // Processor, attempts, approved, declined, down, timed out, errors, no answer yet, took over, approval, failure.
        Row(html, "alpha")[..11].ShouldBe(["alpha", "2", "1", "0", "1", "0", "0", "0", "0", "100.0 %", "50.0 %"]);
        Row(html, "charlie")[..11].ShouldBe(["charlie", "1", "1", "0", "0", "0", "0", "0", "1", "100.0 %", "0.0 %"]);
        Row(html, "bravo")[1..].ShouldBe(["0", "0", "0", "0", "0", "0", "0", "0", "—", "—", "—", "—"]);
        Row(html, "alpha")[12].ShouldStartWith("≤ "); // Real time here: the exact range varies from run to run.
        html.ShouldContain("<tr data-latency=\"alpha\">");
        html.ShouldContain("href=\"metrics\"");
    }

    [Theory]
    [InlineData("?from=yesterday", "Check the days: one of them is not a date.")]
    [InlineData("?from=2038-03-11&to=2038-03-10", "The first day cannot be after the last one.")]
    [InlineData("?from=2038-01-01&to=2038-04-03", "Choose at most 92 days.")]
    public async Task A_wrong_period_says_what_is_wrong(string query, string message)
    {
        var (browser, _) = await panel.SignedUpAsync(api);

        (await browser.ReadPageAsync("/metrics" + query)).ShouldContain(message);
    }

    [Fact]
    public async Task Only_a_signed_in_person_sees_the_metrics()
    {
        var anonymous = await panel.Browser().GetAsync("/metrics", CancellationToken);

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        anonymous.RedirectTarget().ShouldStartWith("/sign-in");
    }

    // The text of each cell in the processor's row.
    private static string[] Row(string html, string processor)
    {
        var row = Regex.Match(html, $"<tr data-processor=\"{processor}\">(?<cells>.*?)</tr>", RegexOptions.Singleline);
        row.Success.ShouldBeTrue();
        return [.. Cell().Matches(row.Groups["cells"].Value).Select(cell => Tag().Replace(cell.Groups["text"].Value, string.Empty).Trim())];
    }

    [GeneratedRegex("<td[^>]*>(?<text>.*?)</td>", RegexOptions.Singleline)]
    private static partial Regex Cell();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();
}
