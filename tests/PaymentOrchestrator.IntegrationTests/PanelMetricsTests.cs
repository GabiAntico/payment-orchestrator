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

    [Fact]
    public async Task Charts_compare_the_processors_with_their_values_at_the_bar_tips()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        await merchant.CreatePaymentAsync();                                    // alpha approves.
        await merchant.CreatePaymentAsync("tok_declined_insufficient_funds");   // alpha: the issuer says no.
        await merchant.CreatePaymentAsync("tok_alpha_unavailable");             // alpha is down: charlie takes it over.

        var html = WebUtility.HtmlDecode(await browser.ReadPageAsync("/metrics"));

        // Screen readers get every value from the chart's name.
        html.ShouldContain("aria-label=\"Approval rate: alpha 50.0 %, bravo No answers, charlie 100.0 %.\"");
        html.ShouldContain("aria-label=\"Failure rate: alpha 33.3 %, bravo No attempts, charlie 0.0 %.\"");
        html.ShouldContain("aria-label=\"Time to answer (p95): alpha ≤ ");
        // Bars are as long as their value, on a 0 to 100 % axis; a processor with no answers draws none.
        html.ShouldContain("<span class=\"bar\" style=\"width: 50%\"></span>");
        html.ShouldContain("<span class=\"bar\" style=\"width: 33.33%\"></span>");
        html.ShouldContain("title=\"1 approved of 2 answers\"");
        html.ShouldContain("<span class=\"bar-value none\">No answers</span>");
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
