using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using PaymentOrchestrator.Api.Merchants;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// Deployed, the API and the panel sit behind the hosting platform's proxy, which ends HTTPS and appends the
// client's address to X-Forwarded-For. ASPNETCORE_FORWARDEDHEADERS_ENABLED makes them trust it (D-044).
public class BehindAProxyTests(ApiFactory factory)
{
    private const string Trusted = "FORWARDEDHEADERS_ENABLED";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_client_address_has_its_own_anonymous_budget_and_a_client_cannot_choose_its_own()
    {
        await using var api = Api(trustProxy: true);
        var client = api.CreateClient();

        (await RegisterFromAsync(client, "203.0.113.10")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await RegisterFromAsync(client, "203.0.113.10")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await RegisterFromAsync(client, "203.0.113.20")).StatusCode.ShouldBe(HttpStatusCode.Created);

        // A client can send the header too, but the proxy appends the address it saw: only the last one counts.
        (await RegisterFromAsync(client, "203.0.113.99, 203.0.113.10")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Without_the_setting_the_header_is_ignored()
    {
        await using var api = Api(trustProxy: false);
        var client = api.CreateClient();

        (await RegisterFromAsync(client, "203.0.113.10")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await RegisterFromAsync(client, "203.0.113.20")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData(true, "https")]
    [InlineData(false, "http")]
    public async Task The_panel_sends_people_to_addresses_with_the_scheme_they_used(bool trustProxy, string scheme)
    {
        await using var panel = new PanelFactory(factory);
        await using var deployed = panel.WithWebHostBuilder(builder => builder.UseSetting(Trusted, trustProxy ? "true" : "false"));
        var browser = deployed.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/payments");
        request.Headers.Add("X-Forwarded-Proto", "https");

        var response = await browser.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().Scheme.ShouldBe(scheme);
        response.Headers.Location.AbsolutePath.ShouldBe("/sign-in");
    }

    private WebApplicationFactory<Program> Api(bool trustProxy) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting(Trusted, trustProxy ? "true" : "false")
            .UseSetting("RateLimiting:Anonymous:PermitLimit", 1.ToString(CultureInfo.InvariantCulture)));

    private static async Task<HttpResponseMessage> RegisterFromAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/merchants")
        {
            Content = JsonContent.Create(new RegisterMerchantRequest("Proxied Store")),
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return await client.SendAsync(request, CancellationToken);
    }
}
