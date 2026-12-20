using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// What reconciliation found, in the panel. A day is reconciled once, so the tests use 2039, a year no other test
// class uses, and each test a month of its own.
public sealed partial class PanelReconciliationTests(ApiFactory factory)
{
    private const string Page = "/reconciliation";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_lists_the_merchants_discrepancies_newest_day_first_with_their_payments()
    {
        var day = new DateTimeOffset(2039, 2, 10, 10, 0, 0, TimeSpan.Zero);
        var (api, time) = WithClock(day);
        await using var _ = api;
        await using var panel = new PanelFactory(api);
        var (browser, merchant, email) = await SignUpAsync(panel, api);
        var notSettled = await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementMissing);
        var wrongFee = await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementFeeMismatch);
        time.Advance(TimeSpan.FromDays(1));
        var wrongAmount = await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementAmountMismatch);
        await ReconcileUpToAsync(api, time, day.AddDays(1));
        (await browser.SignInAsync(email, "correct horse battery")).StatusCode.ShouldBe(HttpStatusCode.Redirect); // The token aged a day.

        var html = WebUtility.HtmlDecode(await browser.ReadPageAsync(Page));

        // Two a page in the tests: the next page has the rest.
        Rows(html).Count.ShouldBe(2);
        Rows(html)[0][0].ShouldBe("2039-02-11");
        var next = PanelPages.NextPageLink(html);
        next.ShouldNotBeNull();
        var second = WebUtility.HtmlDecode(await browser.ReadPageAsync(next));
        second.ShouldContain("First page");
        PanelPages.NextPageLink(second).ShouldBeNull();
        List<string[]> all = [.. Rows(html), .. Rows(second)];

        all.Select(row => (row[0], row[2], row[7])).ShouldBe(
            [
                ("2039-02-11", "Different amount", wrongAmount.Id.ToString()),
                ("2039-02-10", "Not settled", notSettled.Id.ToString()),
                ("2039-02-10", "Different fee", wrongFee.Id.ToString()),
            ],
            ignoreOrder: true);
        var fee = all.Single(row => row[2] == "Different fee");
        (fee[1], fee[3], fee[4], fee[5]).ShouldBe(("alpha", "Capture", "10.50 USD", "10.50 USD"));
        fee[6].ShouldStartWith("Fee ");
        all.Single(row => row[2] == "Not settled")[4].ShouldBe("—");
        (html + second).ShouldContain($"href=\"payments/{wrongFee.Id}\"");
        html.ShouldContain("href=\"reconciliation\"");

        var onlyFees = WebUtility.HtmlDecode(await browser.ReadPageAsync($"{Page}?kind=FeeMismatch&processor=alpha&from=2039-02-10&to=2039-02-10"));
        Rows(onlyFees).ShouldHaveSingleItem()[7].ShouldBe(wrongFee.Id.ToString());
    }

    [Fact]
    public async Task A_merchant_with_nothing_to_fix_is_told_so_and_another_ones_discrepancies_stay_out()
    {
        var day = new DateTimeOffset(2039, 3, 10, 10, 0, 0, TimeSpan.Zero);
        var (api, time) = WithClock(day);
        await using var _ = api;
        await using var panel = new PanelFactory(api);
        var (browser, _, email) = await SignUpAsync(panel, api);
        await (await api.MerchantClientAsync()).CapturedPaymentAsync(SimulatedProcessor.SettlementMissing); // Another merchant's.
        await ReconcileUpToAsync(api, time, day);
        await browser.SignInAsync(email, "correct horse battery");

        var html = await browser.ReadPageAsync(Page);

        html.ShouldContain("Nothing to fix: every settled capture and refund matched your records.");
        html.ShouldNotContain("data-discrepancy-id");
        (await browser.ReadPageAsync($"{Page}?kind=StatusMismatch")).ShouldContain("Nothing matches these filters.");
    }

    [Theory]
    [InlineData("?kind=Nope", "Check the filters")]
    [InlineData("?from=2039-01-02&to=2039-01-01", "The first day cannot be after the last one.")]
    [InlineData("?after=not-an-id", "Check the filters")]
    [InlineData("?to=yesterday", "Check the filters")]
    public async Task Wrong_filters_say_what_is_wrong(string query, string message)
    {
        await using var panel = new PanelFactory(factory);
        var (browser, _) = await panel.SignedUpAsync(factory);

        (await browser.ReadPageAsync(Page + query)).ShouldContain(message);
    }

    [Fact]
    public async Task Only_a_signed_in_person_sees_reconciliation()
    {
        await using var panel = new PanelFactory(factory);

        var anonymous = await panel.Browser().GetAsync(Page, CancellationToken);

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        anonymous.RedirectTarget().ShouldStartWith("/sign-in");
    }

    private static async Task<(HttpClient Browser, HttpClient Merchant, string Email)> SignUpAsync(
        PanelFactory panel, WebApplicationFactory<Program> api)
    {
        var browser = panel.Browser();
        var email = PanelPages.NewEmail();
        var page = await browser.SignUpAsync(email);
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        var merchant = api.CreateClient();
        merchant.DefaultRequestHeaders.Add("X-Api-Key", PanelPages.ApiKey(await page.Content.ReadAsStringAsync(CancellationToken)));
        return (browser, merchant, email);
    }

    // The text of each cell of each discrepancy's row.
    private static List<string[]> Rows(string html) =>
        [.. Row().Matches(html).Select(row =>
            Cell().Matches(row.Groups["cells"].Value).Select(cell => Tag().Replace(cell.Groups["text"].Value, string.Empty).Trim()).ToArray())];

    private (WebApplicationFactory<Program> Api, FakeTimeProvider Time) WithClock(DateTimeOffset now)
    {
        var time = new FakeTimeProvider(now);
        return (factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time))), time);
    }

    // Moves the clock to when the last day is due, and runs the reconciliation job.
    private static async Task ReconcileUpToAsync(WebApplicationFactory<Program> api, FakeTimeProvider time, DateTimeOffset lastDay)
    {
        time.SetUtcNow(new DateTimeOffset(lastDay.Date.AddDays(1), TimeSpan.Zero) + ReconciliationService.Margin + TimeSpan.FromMinutes(1));
        await api.Services.GetRequiredService<ReconciliationJob>().RunOnceAsync(CancellationToken);
    }

    [GeneratedRegex("<tr data-discrepancy-id=\"[^\"]+\">(?<cells>.*?)</tr>", RegexOptions.Singleline)]
    private static partial Regex Row();

    [GeneratedRegex("<td[^>]*>(?<text>.*?)</td>", RegexOptions.Singleline)]
    private static partial Regex Cell();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();
}
