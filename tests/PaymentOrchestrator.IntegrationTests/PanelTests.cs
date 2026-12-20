using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Accounts;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The panel and the real API, both in memory: what a person sees in the browser (D-039).
public sealed class PanelTests : IAsyncDisposable
{
    private const string Password = "correct horse battery";

    private readonly ApiFactory api;
    private readonly PanelFactory panel;

    public PanelTests(ApiFactory api)
    {
        this.api = api;
        panel = new PanelFactory(api);
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => panel.DisposeAsync();

    [Fact]
    public async Task Signing_up_shows_the_api_key_once_and_opens_the_payments()
    {
        var browser = panel.Browser();

        var signedUp = await browser.SignUpAsync(PanelPages.NewEmail(), Password);

        signedUp.StatusCode.ShouldBe(HttpStatusCode.OK);
        signedUp.SetsSession().ShouldBeTrue();
        PanelPages.SessionCookies(signedUp).ShouldAllBe(cookie => cookie.Contains("httponly", StringComparison.OrdinalIgnoreCase));
        signedUp.CacheControl().ShouldNotBeNull().NoStore.ShouldBeTrue();
        var html = await signedUp.Content.ReadAsStringAsync(CancellationToken);
        html.ShouldNotContain(Password);

        // The key works with the API: a payment made with it shows in the panel.
        var merchant = api.CreateClient();
        merchant.DefaultRequestHeaders.Add("X-Api-Key", PanelPages.ApiKey(html));
        (await browser.ReadPageAsync("/payments")).ShouldContain("No payments yet");
        var payment = await merchant.CreatePaymentAsync();

        var list = await browser.ReadPageAsync("/payments");

        PanelPages.PaymentIds(list).ShouldBe([payment.Id]);
        list.ShouldContain("10.50 USD");
        list.ShouldContain("Authorized");

        // Shown once: the sign-up page does not show it again.
        (await browser.ReadPageAsync("/sign-up")).ShouldNotContain("api-key");
    }

    [Fact]
    public async Task The_payments_need_a_signed_in_person()
    {
        var response = await panel.Browser().GetAsync("/payments?status=Declined", CancellationToken);

        response.RedirectTarget().ShouldBe("/sign-in?ReturnUrl=%2Fpayments%3Fstatus%3DDeclined");
    }

    [Fact]
    public async Task A_wrong_password_signs_nobody_in()
    {
        var email = await SignUpThroughTheApiAsync();
        var browser = panel.Browser();

        var response = await browser.SignInAsync(email, "a wrong password, surely");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.SetsSession().ShouldBeFalse();
        var html = await response.Content.ReadAsStringAsync(CancellationToken);
        html.ShouldContain("The email or the password is wrong.");
        html.ShouldNotContain("a wrong password, surely");
        (await browser.GetAsync("/payments", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Theory]
    [InlineData("/payments?status=Declined", "/payments?status=Declined")]
    [InlineData("https://evil.example/", "/payments")]
    [InlineData("//evil.example/", "/payments")]
    [InlineData("/\\evil.example/", "/payments")]
    public async Task Signing_in_goes_back_only_to_a_panel_page(string returnUrl, string expected)
    {
        var email = await SignUpThroughTheApiAsync();

        var response = await panel.Browser().SignInAsync(email, Password, $"/sign-in?ReturnUrl={Uri.EscapeDataString(returnUrl)}");

        response.SetsSession().ShouldBeTrue();
        response.RedirectTarget().ShouldBe(expected);
    }

    [Fact]
    public async Task The_list_is_filtered_and_paged_newest_first()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var first = await merchant.CreatePaymentAsync();
        var declined = await merchant.CreatePaymentAsync(SimulatedProcessor.DeclinedInsufficientFunds);
        var last = await merchant.CreatePaymentAsync();

        var firstPage = await browser.ReadPageAsync("/payments");
        PanelPages.PaymentIds(firstPage).ShouldBe([last.Id, declined.Id]);
        var next = PanelPages.NextPageLink(firstPage).ShouldNotBeNull();

        var secondPage = await browser.ReadPageAsync(next);
        PanelPages.PaymentIds(secondPage).ShouldBe([first.Id]);
        PanelPages.NextPageLink(secondPage).ShouldBeNull();
        secondPage.ShouldContain("First page");

        var declinedOnly = await browser.ReadPageAsync("/payments?status=Declined&from=&to=");
        PanelPages.PaymentIds(declinedOnly).ShouldBe([declined.Id]);
        declinedOnly.ShouldContain("insufficient_funds");

        (await browser.ReadPageAsync("/payments?status=Captured")).ShouldContain("No payments match these filters.");
        (await browser.ReadPageAsync("/payments?status=Settled")).ShouldContain("Check the filters");
        (await browser.ReadPageAsync("/payments?from=2030-01-02&to=2030-01-01")).ShouldContain("The first day cannot be after the last one.");
    }

    [Fact]
    public async Task Signing_out_ends_the_session_and_needs_the_form()
    {
        var (browser, _) = await panel.SignedUpAsync(api);

        // Without the page's antiforgery token, as another site would post it: refused.
        using var forged = new FormUrlEncodedContent([]);
        (await browser.PostAsync("/sign-out", forged, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await browser.GetAsync("/payments", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var response = await browser.SubmitAsync("/payments", new Dictionary<string, string>(), "/sign-out");

        response.RedirectTarget().ShouldBe("/sign-in");
        response.ClearsSession().ShouldBeTrue();
        (await browser.GetAsync("/payments", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task An_expired_token_sends_the_person_back_to_sign_in()
    {
        // The API's clock runs ahead of the panel's: the API refuses the token while the cookie still holds it.
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var clockedApi = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time)));
        await using var clockedPanel = new PanelFactory(clockedApi);
        var (browser, _) = await clockedPanel.SignedUpAsync(clockedApi);
        (await browser.GetAsync("/payments", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        time.Advance(TimeSpan.FromHours(2));

        var response = await browser.GetAsync("/payments?status=Authorized", CancellationToken);

        response.RedirectTarget().ShouldBe("/sign-in?returnUrl=%2Fpayments%3Fstatus%3DAuthorized");
        response.ClearsSession().ShouldBeTrue();
    }

    // An account made with the API, so a test can sign in to the panel with it.
    private async Task<string> SignUpThroughTheApiAsync()
    {
        var email = PanelPages.NewEmail();
        var response = await api.CreateClient().PostAsJsonAsync("/api/v1/auth/sign-up", new SignUpRequest("Panel Store", email, Password), CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return email;
    }
}
