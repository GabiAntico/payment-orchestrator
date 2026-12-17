using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Merchants;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class MerchantTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Registering_returns_the_key_once_and_the_key_authenticates_the_merchant()
    {
        var response = await factory.CreateClient()
            .PostAsJsonAsync("/api/v1/merchants", new RegisterMerchantRequest("  Acme Store  "), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location!.ToString().ShouldEndWith("/api/v1/merchants/me");
        var registered = (await response.Content.ReadFromJsonAsync<RegisteredMerchantResponse>(CancellationToken))!;
        registered.Name.ShouldBe("Acme Store");
        registered.ApiKey.ShouldStartWith("po_test_");

        var me = await GetCurrentMerchantAsync(registered.ApiKey);

        me.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await me.Content.ReadAsStringAsync(CancellationToken);
        body.ShouldNotContain(registered.ApiKey);
        var merchant = (await me.Content.ReadFromJsonAsync<MerchantResponse>(CancellationToken))!;
        merchant.Id.ShouldBe(registered.Id);
        merchant.ApiKeyHint.ShouldBe(registered.ApiKey[..12]);
    }

    [Fact]
    public async Task Each_key_authenticates_only_its_own_merchant()
    {
        var first = await RegisterAsync("First Store");
        var second = await RegisterAsync("Second Store");

        var merchant = await (await GetCurrentMerchantAsync(second.ApiKey))
            .Content.ReadFromJsonAsync<MerchantResponse>(CancellationToken);

        merchant!.Id.ShouldBe(second.Id);
        merchant.Id.ShouldNotBe(first.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-key")]
    [InlineData("po_test_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Requests_without_a_valid_key_are_rejected(string? apiKey)
    {
        var response = await GetCurrentMerchantAsync(apiKey);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldBe(ApiKeyAuthentication.SchemeName);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Registering_with_a_blank_name_returns_validation_problem_details(string? name)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/merchants")
        {
            Content = JsonContent.Create(new { name }),
        };
        request.Headers.Add("X-Correlation-Id", "register-invalid");

        var response = await factory.CreateClient().SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(CancellationToken))!;
        problem.Errors.ShouldContainKey("Name");
        problem.Extensions["correlationId"]?.ToString().ShouldBe("register-invalid");
    }

    [Fact]
    public async Task Registering_with_a_name_longer_than_100_characters_is_rejected()
    {
        var response = await factory.CreateClient()
            .PostAsJsonAsync("/api/v1/merchants", new RegisterMerchantRequest(new string('a', 101)), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<RegisteredMerchantResponse> RegisterAsync(string name)
    {
        var response = await factory.CreateClient()
            .PostAsJsonAsync("/api/v1/merchants", new RegisterMerchantRequest(name), CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisteredMerchantResponse>(CancellationToken))!;
    }

    private async Task<HttpResponseMessage> GetCurrentMerchantAsync(string? apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/merchants/me");
        if (apiKey is not null)
        {
            request.Headers.Add(ApiKeyAuthentication.HeaderName, apiKey);
        }

        return await factory.CreateClient().SendAsync(request, CancellationToken);
    }
}
