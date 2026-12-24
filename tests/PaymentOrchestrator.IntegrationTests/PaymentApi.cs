using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Merchants;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>Calls to the payments API shared by the tests.</summary>
internal static class PaymentApi
{
    /// <summary>The API's JSON: enums by name.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>A client authenticated as a newly registered merchant.</summary>
    public static async Task<HttpClient> MerchantClientAsync(this WebApplicationFactory<Program> api)
    {
        var client = api.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/merchants", new RegisterMerchantRequest("Test Store"), CancellationToken);
        var merchant = (await response.Content.ReadFromJsonAsync<RegisteredMerchantResponse>(CancellationToken))!;
        client.DefaultRequestHeaders.Add(ApiKeyAuthentication.HeaderName, merchant.ApiKey);

        return client;
    }

    /// <summary>A client of another version of the API (other services) that calls as the same merchant.</summary>
    public static HttpClient ClientAs(this WebApplicationFactory<Program> api, HttpClient merchant)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(
            ApiKeyAuthentication.HeaderName, merchant.DefaultRequestHeaders.GetValues(ApiKeyAuthentication.HeaderName));
        return client;
    }

    /// <summary>A 10.50 payment, USD by default; Authorized with the default token.</summary>
    public static async Task<PaymentResponse> CreatePaymentAsync(
        this HttpClient client, string token = "tok_approved", Currency currency = Currency.USD, string? reference = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments")
        {
            Content = JsonContent.Create(new CreatePaymentRequest(1050, currency, token, reference), options: Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        return await response.ReadAsync<PaymentResponse>();
    }

    public static async Task<PaymentResponse> CapturedPaymentAsync(this HttpClient client, string token = "tok_approved")
    {
        var payment = await client.CreatePaymentAsync(token);
        (await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken)).EnsureSuccessStatusCode();

        return await client.GetPaymentAsync(payment.Id);
    }

    public static async Task<PaymentResponse> GetPaymentAsync(this HttpClient client, Guid id) =>
        await (await client.GetAsync($"/api/v1/payments/{id}", CancellationToken)).ReadAsync<PaymentResponse>();

    /// <summary>The types of the payment's events, oldest first, such as <c>payment.authorized</c>.</summary>
    public static async Task<string[]> GetEventTypesAsync(this HttpClient client, Guid id) =>
        [.. (await (await client.GetAsync($"/api/v1/payments/{id}/events", CancellationToken)).ReadAsync<List<PaymentEventPayload>>())
            .Select(paymentEvent => paymentEvent.Type)];

    /// <summary>The same payment, attempts and refunds included: records compare their lists by reference.</summary>
    public static void ShouldBeSamePaymentAs(this PaymentResponse actual, PaymentResponse expected)
    {
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentNullException.ThrowIfNull(expected);
        var withoutLists = (PaymentResponse payment) => payment with { Attempts = [], Refunds = [] };
        withoutLists(actual).ShouldBe(withoutLists(expected));
        actual.Attempts.ShouldBe(expected.Attempts);
        actual.Refunds.ShouldBe(expected.Refunds);
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json, CancellationToken))!;

    public static async Task ShouldBeProblemAsync(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.ReadAsync<ProblemDetails>();
        problem.Extensions["code"]?.ToString().ShouldBe(code);
        problem.Extensions.ShouldContainKey("correlationId");
    }
}
