using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using PaymentOrchestrator.Api.Accounts;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Merchants;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>Each test runs its own API host with small limits, sharing the test database.</summary>
public class RateLimitingTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anonymous_calls_beyond_the_limit_get_429_problem_details_with_retry_after()
    {
        await using var api = WithLimits(anonymous: 2, merchant: 10000);
        var client = api.CreateClient();

        (await RegisterAsync(client)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await RegisterAsync(client)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var rejected = await RegisterAsync(client);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter?.Delta.ShouldNotBeNull();
        rejected.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Each_merchant_has_its_own_budget()
    {
        await using var api = WithLimits(anonymous: 10000, merchant: 2);
        var client = api.CreateClient();
        var busyMerchantKey = await RegisterAndGetKeyAsync(client);
        var otherMerchantKey = await RegisterAndGetKeyAsync(client);

        (await GetCurrentMerchantAsync(client, busyMerchantKey)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetCurrentMerchantAsync(client, busyMerchantKey)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetCurrentMerchantAsync(client, busyMerchantKey)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        (await GetCurrentMerchantAsync(client, otherMerchantKey)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sign_in_attempts_count_per_ip_even_with_a_valid_api_key()
    {
        await using var api = WithLimits(anonymous: 3, merchant: 10000);
        var client = api.CreateClient();
        var email = $"user-{Guid.NewGuid():N}@example.com";
        var signUp = await client.PostAsJsonAsync(
            "/api/v1/auth/sign-up", new SignUpRequest("Rate Limited Store", email, "correct horse battery"), CancellationToken);
        var apiKey = (await signUp.Content.ReadFromJsonAsync<SignedUpResponse>(CancellationToken))!.ApiKey;

        // The key is valid, but a password guess still spends the IP's anonymous budget.
        (await GuessPasswordAsync(client, email, apiKey)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await GuessPasswordAsync(client, email, apiKey)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await GuessPasswordAsync(client, email, apiKey)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Health_checks_are_never_limited()
    {
        await using var api = WithLimits(anonymous: 1, merchant: 1);
        var client = api.CreateClient();

        for (var i = 0; i < 3; i++)
        {
            (await client.GetAsync("/health", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    private WebApplicationFactory<Program> WithLimits(int anonymous, int merchant) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting("RateLimiting:Anonymous:PermitLimit", anonymous.ToString(CultureInfo.InvariantCulture))
            .UseSetting("RateLimiting:Merchant:PermitLimit", merchant.ToString(CultureInfo.InvariantCulture)));

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/v1/merchants", new RegisterMerchantRequest("Rate Limited Store"), CancellationToken);

    private static async Task<string> RegisterAndGetKeyAsync(HttpClient client)
    {
        var response = await RegisterAsync(client);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisteredMerchantResponse>(CancellationToken))!.ApiKey;
    }

    private static Task<HttpResponseMessage> GuessPasswordAsync(HttpClient client, string email, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/token")
        {
            Content = JsonContent.Create(new TokenRequest(email, "a wrong guess!!")),
        };
        request.Headers.Add(ApiKeyAuthentication.HeaderName, apiKey);
        return client.SendAsync(request, CancellationToken);
    }

    private static Task<HttpResponseMessage> GetCurrentMerchantAsync(HttpClient client, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/merchants/me");
        request.Headers.Add(ApiKeyAuthentication.HeaderName, apiKey);
        return client.SendAsync(request, CancellationToken);
    }
}
