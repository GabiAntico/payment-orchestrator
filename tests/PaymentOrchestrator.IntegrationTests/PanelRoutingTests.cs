using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using PaymentOrchestrator.Api.Routing;
using PaymentOrchestrator.Domain.Common;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The routing rules editor in the panel, saved only from the revision it was opened at (D-041).
public sealed partial class PanelRoutingTests : IAsyncDisposable
{
    private const string Page = "/routing";
    private const string RulesPath = "/api/v1/routing-rules";

    private readonly ApiFactory api;
    private readonly PanelFactory panel;

    public PanelRoutingTests(ApiFactory api)
    {
        this.api = api;
        panel = new PanelFactory(api);
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => panel.DisposeAsync();

    [Fact]
    public async Task The_page_shows_the_default_route_and_the_processors()
    {
        var (browser, _) = await panel.SignedUpAsync(api);

        var html = await browser.ReadPageAsync(Page);

        html.ShouldContain("No rules: every payment goes to the cheapest processor that accepts its currency.");
        html.ShouldContain("<tr data-processor=\"alpha\">");
        html.ShouldContain("<tr data-processor=\"charlie\">");
        html.ShouldContain("1.90 %");
        WebUtility.HtmlDecode(html).ShouldContain("2.90 % + 250.00 ARS, 0.30 USD"); // Blazor writes + as &#x2B;.
        html.ShouldContain("href=\"routing\"");

        // Enter in a field presses the form's first button: it is Save.
        ActionButton().Match(html).Groups["action"].Value.ShouldBe("save");

        var anonymous = await panel.Browser().GetAsync(Page, CancellationToken);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        anonymous.RedirectTarget().ShouldStartWith("/sign-in");
    }

    [Fact]
    public async Task Rules_added_in_the_panel_are_saved_in_order_and_kept_as_they_were_typed()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);

        var html = await PressAsync(browser, await browser.ReadPageAsync(Page), "add");
        html = await PressAsync(browser, html, "add", new()
        {
            ["Input.Rules[0].Currency"] = "USD",
            ["Input.Rules[0].MinAmount"] = "500",
            ["Input.Rules[0].Processors[0]"] = "bravo",
            ["Input.Rules[0].Processors[1]"] = "charlie",
        });
        html.ShouldContain("<tr data-rule=\"2\">");
        html.ShouldContain("value=\"500\"");
        (await RulesAsync(merchant)).Rules.ShouldBeEmpty(); // Nothing is saved until Save.

        var saved = await PostAsync(browser, html, "save", new()
        {
            ["Input.Rules[1].Currency"] = "ARS",
            ["Input.Rules[1].Processors[0]"] = "bravo",
        });

        saved.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        saved.RedirectTarget().ShouldBe("/routing?saved=true");
        var rules = await RulesAsync(merchant);
        rules.Rules.Select(Describe).ShouldBe(["USD|50000||bravo,charlie", "ARS|||bravo"]);
        var page = await browser.ReadPageAsync(saved.RedirectTarget());
        page.ShouldContain("Rules saved.");
        page.ShouldContain("value=\"500.00\"");
        page.ShouldContain("&quot;1&quot;"); // The form now edits revision 1.
    }

    [Fact]
    public async Task Moving_and_removing_rules_changes_the_form_and_only_save_changes_the_rules()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        await ReplaceThroughTheApiAsync(merchant, new RoutingRuleDto(Currency.USD, null, null, ["charlie"]), new RoutingRuleDto(Currency.ARS, null, null, ["bravo"]));

        var html = await PressAsync(browser, await browser.ReadPageAsync(Page), "down-0");
        Fields(html)["Input.Rules[0].Currency"].ShouldBe("ARS");
        Fields(html)["Input.Rules[1].Currency"].ShouldBe("USD");
        (await RulesAsync(merchant)).Rules.Select(Describe).ShouldBe(["USD|||charlie", "ARS|||bravo"]);

        html = await PressAsync(browser, html, "remove-1");
        html.ShouldNotContain("<tr data-rule=\"2\">");
        (await PostAsync(browser, html, "save")).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await RulesAsync(merchant)).Rules.Select(Describe).ShouldBe(["ARS|||bravo"]);
    }

    [Theory]
    [InlineData("", "5", "", "alpha", "", "Rule 1: an amount range needs a currency.")]
    [InlineData("USD", "10", "5", "alpha", "", "Rule 1: the minimum is more than the maximum.")]
    [InlineData("ARS", "", "", "charlie", "", "Rule 1: charlie does not accept ARS.")]
    [InlineData("USD", "", "", "alpha", "alpha", "Rule 1: alpha is chosen twice.")]
    [InlineData("USD", "", "", "", "", "Rule 1: choose at least one processor.")]
    [InlineData("USD", "1.234", "", "alpha", "", "Rule 1: the minimum must be an amount such as 500.00")]
    public async Task A_rule_to_fix_is_refused_by_the_panel_saying_what_to_fix(
        string currency, string min, string max, string first, string second, string message)
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var html = await PressAsync(browser, await browser.ReadPageAsync(Page), "add");

        var refused = await PostAsync(browser, html, "save", new()
        {
            ["Input.Rules[0].Currency"] = currency,
            ["Input.Rules[0].MinAmount"] = min,
            ["Input.Rules[0].MaxAmount"] = max,
            ["Input.Rules[0].Processors[0]"] = first,
            ["Input.Rules[0].Processors[1]"] = second,
        });

        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync(CancellationToken)).ShouldContain(message);
        (await ETagAsync(merchant)).ShouldBe("\"0\"");
    }

    [Fact]
    public async Task Rules_saved_by_someone_else_meanwhile_are_shown_and_not_overwritten()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var html = await PressAsync(browser, await browser.ReadPageAsync(Page), "add");

        // Another tab, or a script with the API key, saves first.
        await ReplaceThroughTheApiAsync(merchant, new RoutingRuleDto(Currency.ARS, null, null, ["bravo"]));
        var refused = await PostAsync(browser, html, "save", new()
        {
            ["Input.Rules[0].Currency"] = "USD",
            ["Input.Rules[0].Processors[0]"] = "charlie",
        });

        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await refused.Content.ReadAsStringAsync(CancellationToken);
        page.ShouldContain("Someone saved other rules while you were editing these");
        page.ShouldContain("<li>ARS: bravo</li>");
        Fields(page)["Input.Rules[0].Processors[0]"].ShouldBe("charlie"); // The person's edit is still there.
        (await RulesAsync(merchant)).Rules.Select(Describe).ShouldBe(["ARS|||bravo"]);

        // Having seen them, the person saves again: now it knowingly replaces them.
        (await PostAsync(browser, page, "save")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await RulesAsync(merchant)).Rules.Select(Describe).ShouldBe(["USD|||charlie"]);
    }

    // Presses a button of the form, with these fields changed, and returns the page that answers.
    private static async Task<string> PressAsync(HttpClient browser, string html, string action, Dictionary<string, string>? changes = null)
    {
        var response = await PostAsync(browser, html, action, changes);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync(CancellationToken);
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient browser, string html, string action, Dictionary<string, string>? changes = null)
    {
        var form = Fields(html);
        foreach (var (name, value) in changes ?? [])
        {
            form[name] = value;
        }

        form["Input.Action"] = action;
        using var content = new FormUrlEncodedContent(form);
        return await browser.PostAsync(Page, content, CancellationToken);
    }

    // What a browser sends for the page's forms: hidden fields, text fields and each list's chosen option.
    private static Dictionary<string, string> Fields(string html)
    {
        var fields = PanelPages.FormFields(html);
        foreach (Match input in TextField().Matches(html))
        {
            fields[input.Groups["name"].Value] = WebUtility.HtmlDecode(input.Groups["value"].Value);
        }

        foreach (Match select in Select().Matches(html))
        {
            var chosen = ChosenOption().Match(select.Groups["options"].Value);
            fields[select.Groups["name"].Value] = chosen.Success ? WebUtility.HtmlDecode(chosen.Groups["value"].Value) : string.Empty;
        }

        return fields;
    }

    private static async Task ReplaceThroughTheApiAsync(HttpClient merchant, params RoutingRuleDto[] rules) =>
        (await merchant.PutAsJsonAsync(RulesPath, new ReplaceRoutingRulesRequest(rules), PaymentApi.Json, CancellationToken))
            .EnsureSuccessStatusCode();

    private static async Task<RoutingRulesResponse> RulesAsync(HttpClient merchant) =>
        await (await merchant.GetAsync(RulesPath, CancellationToken)).ReadAsync<RoutingRulesResponse>();

    private static async Task<string?> ETagAsync(HttpClient merchant) =>
        (await merchant.GetAsync(RulesPath, CancellationToken)).Headers.ETag?.Tag;

    private static string Describe(RoutingRuleDto rule) =>
        $"{rule.Currency}|{rule.MinAmount}|{rule.MaxAmount}|{string.Join(",", rule.Processors)}";

    [GeneratedRegex("<button type=\"submit\" name=\"Input.Action\" value=\"(?<action>[^\"]+)\"")]
    private static partial Regex ActionButton();

    [GeneratedRegex("<input name=\"(?<name>Input\\.Rules\\[[^\"]+)\"(?: value=\"(?<value>[^\"]*)\")?")]
    private static partial Regex TextField();

    [GeneratedRegex("<select name=\"(?<name>[^\"]+)\"[^>]*>(?<options>.*?)</select>", RegexOptions.Singleline)]
    private static partial Regex Select();

    [GeneratedRegex("<option value=\"(?<value>[^\"]*)\" selected")]
    private static partial Regex ChosenOption();
}
