extern alias web;

using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using PanelApiClient = web::PaymentOrchestrator.Web.Api.PanelApiClient;
using PanelProgram = web::Program;

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>The panel's host, calling the given API host in memory, as it calls the API over HTTP when deployed.</summary>
internal sealed class PanelFactory(WebApplicationFactory<Program> api) : WebApplicationFactory<PanelProgram>
{
    /// <summary>Small pages, so a few payments fill more than one.</summary>
    public const int PageSize = 2;

    /// <summary>A browser: it keeps the panel's cookies and does not follow redirects, so the tests see them.</summary>
    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("PanelApi:BaseUrl", "http://api/");
        builder.UseSetting("PanelApi:PageSize", PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.ConfigureTestServices(services =>
            services.AddHttpClient<PanelApiClient>().ConfigurePrimaryHttpMessageHandler(() => api.Server.CreateHandler()));
    }
}

/// <summary>What a browser does with the panel's pages: reads them and submits their forms.</summary>
internal static partial class PanelPages
{
    public const string SessionCookie = "po_panel";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>
    /// Opens the page and submits its form with these fields, plus the hidden ones the page has (form name,
    /// antiforgery token), to the page itself or to the form's action.
    /// </summary>
    public static async Task<HttpResponseMessage> SubmitAsync(
        this HttpClient browser, string path, IReadOnlyDictionary<string, string> fields, string? action = null)
    {
        var page = await browser.GetAsync(path, CancellationToken);
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        var form = FormFields(await page.Content.ReadAsStringAsync(CancellationToken));
        foreach (var (name, value) in fields)
        {
            form[name] = value;
        }

        using var content = new FormUrlEncodedContent(form);
        return await browser.PostAsync(action ?? path, content, CancellationToken);
    }

    /// <summary>Signs up on the panel: the browser is then signed in. Returns the page that shows the API key.</summary>
    public static Task<HttpResponseMessage> SignUpAsync(this HttpClient browser, string email, string password = "correct horse battery") =>
        browser.SubmitAsync(
            "/sign-up",
            new Dictionary<string, string>
            {
                ["Input.MerchantName"] = "Panel Store",
                ["Input.Email"] = email,
                ["Input.Password"] = password,
            });

    public static Task<HttpResponseMessage> SignInAsync(this HttpClient browser, string email, string password, string path = "/sign-in") =>
        browser.SubmitAsync(path, new Dictionary<string, string> { ["Input.Email"] = email, ["Input.Password"] = password });

    /// <summary>A signed-in browser, and a client of the API with the new merchant's key.</summary>
    public static async Task<(HttpClient Browser, HttpClient Merchant)> SignedUpAsync(this PanelFactory panel, WebApplicationFactory<Program> api)
    {
        var browser = panel.Browser();
        var page = await browser.SignUpAsync(NewEmail());
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        var merchant = api.CreateClient();
        merchant.DefaultRequestHeaders.Add("X-Api-Key", ApiKey(await page.Content.ReadAsStringAsync(CancellationToken)));
        return (browser, merchant);
    }

    public static async Task<string> ReadPageAsync(this HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync(CancellationToken);
    }

    public static string NewEmail() => $"person-{Guid.NewGuid():N}@example.com";

    public static string ApiKey(string html) => ApiKeyElement().Match(html) is { Success: true } match
        ? match.Groups["key"].Value
        : throw new InvalidOperationException("The page shows no API key.");

    /// <summary>The ids of the payments the list shows, in order.</summary>
    public static Guid[] PaymentIds(string html) => [.. PaymentRow().Matches(html).Select(match => Guid.Parse(match.Groups["id"].Value))];

    public static string? NextPageLink(string html) =>
        NextPage().Match(html) is { Success: true } match ? WebUtility.HtmlDecode(match.Groups["href"].Value) : null;

    /// <summary>Whether the response sets the session cookie with a value (signing in) rather than clearing it.</summary>
    public static bool SetsSession(this HttpResponseMessage response) =>
        SessionCookies(response).Any(cookie => !cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    public static bool ClearsSession(this HttpResponseMessage response) =>
        SessionCookies(response).Any(cookie => cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<string> SessionCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.Where(cookie => cookie.StartsWith(SessionCookie + "=", StringComparison.Ordinal))
            : [];

    /// <summary>The redirect's target as a path and query, whether the Location is absolute or not.</summary>
    public static string RedirectTarget(this HttpResponseMessage response)
    {
        response.StatusCode.ShouldBeOneOf(HttpStatusCode.Found, HttpStatusCode.Redirect, HttpStatusCode.SeeOther, HttpStatusCode.TemporaryRedirect);
        var location = response.Headers.Location.ShouldNotBeNull();
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    public static CacheControlHeaderValue? CacheControl(this HttpResponseMessage response) => response.Headers.CacheControl;

    /// <summary>The hidden fields of the page's forms (form name, antiforgery token, idempotency key), as a browser would send them.</summary>
    public static Dictionary<string, string> FormFields(string html)
    {
        var fields = new Dictionary<string, string>();
        foreach (Match input in Input().Matches(html))
        {
            var tag = input.Value;
            if (Attribute(tag, "type") == "hidden" && Attribute(tag, "name") is { } name)
            {
                fields[name] = Attribute(tag, "value") ?? string.Empty;
            }
        }

        return fields;
    }

    private static string? Attribute(string tag, string name) =>
        Regex.Match(tag, $"\\s{name}=\"(?<value>[^\"]*)\"") is { Success: true } match ? WebUtility.HtmlDecode(match.Groups["value"].Value) : null;

    [GeneratedRegex("<input\\b[^>]*>")]
    private static partial Regex Input();

    [GeneratedRegex("<code id=\"api-key\">(?<key>[^<]+)</code>")]
    private static partial Regex ApiKeyElement();

    [GeneratedRegex("<tr data-payment-id=\"(?<id>[0-9a-f-]{36})\"")]
    private static partial Regex PaymentRow();

    [GeneratedRegex("<a href=\"(?<href>[^\"]+)\" rel=\"next\"")]
    private static partial Regex NextPage();
}
