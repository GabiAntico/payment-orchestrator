using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Errors;
using PaymentOrchestrator.Api.Merchants;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class CaptureAndVoidTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_authorized_payment_can_be_captured()
    {
        var client = await MerchantClientAsync(factory);
        var payment = await CreatePaymentAsync(client);

        var response = await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var captured = await ReadAsync<PaymentResponse>(response);
        captured.Status.ShouldBe(PaymentStatus.Captured);
        captured.CapturedAt.ShouldNotBeNull();
        (await ReadAsync<PaymentResponse>(await client.GetAsync($"/api/v1/payments/{payment.Id}", CancellationToken)))
            .Status.ShouldBe(PaymentStatus.Captured);
    }

    [Fact]
    public async Task An_authorized_payment_can_be_voided()
    {
        var client = await MerchantClientAsync(factory);
        var payment = await CreatePaymentAsync(client);

        var response = await client.PostAsync($"/api/v1/payments/{payment.Id}/void", null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadAsync<PaymentResponse>(response)).Status.ShouldBe(PaymentStatus.Voided);
    }

    [Theory]
    [InlineData("tok_approved", "capture", "capture")]
    [InlineData("tok_approved", "capture", "void")]
    [InlineData("tok_approved", "void", "capture")]
    [InlineData("tok_declined_insufficient_funds", null, "capture")]
    [InlineData("tok_processor_timeout", null, "void")]
    public async Task Only_an_authorized_payment_can_be_captured_or_voided(string token, string? first, string then)
    {
        var client = await MerchantClientAsync(factory);
        var payment = await CreatePaymentAsync(client, token);
        if (first is not null)
        {
            (await client.PostAsync($"/api/v1/payments/{payment.Id}/{first}", null, CancellationToken)).EnsureSuccessStatusCode();
        }

        var response = await client.PostAsync($"/api/v1/payments/{payment.Id}/{then}", null, CancellationToken);

        await ShouldBeProblemAsync(response, HttpStatusCode.Conflict, DomainErrorCodes.InvalidPaymentTransition);
    }

    [Fact]
    public async Task An_expired_authorization_cannot_be_captured()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var api = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time)));
        var client = await MerchantClientAsync(api);
        var payment = await CreatePaymentAsync(client);

        time.Advance(Payment.AuthorizationLifetime);
        var response = await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        await ShouldBeProblemAsync(response, HttpStatusCode.Conflict, DomainErrorCodes.AuthorizationExpired);
        (await ReadAsync<PaymentResponse>(await client.GetAsync($"/api/v1/payments/{payment.Id}", CancellationToken)))
            .Status.ShouldBe(PaymentStatus.Authorized);
    }

    [Fact]
    public async Task When_the_processor_does_not_confirm_nothing_changes_and_a_retry_works()
    {
        var client = await MerchantClientAsync(factory);
        var payment = await CreatePaymentAsync(client);
        await using var unavailable = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IPaymentProcessor, UnconfirmingProcessor>()));
        var sameMerchantOnUnavailable = unavailable.CreateClient();
        sameMerchantOnUnavailable.DefaultRequestHeaders.Add(
            ApiKeyAuthentication.HeaderName, client.DefaultRequestHeaders.GetValues(ApiKeyAuthentication.HeaderName));

        var failed = await sameMerchantOnUnavailable.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        await ShouldBeProblemAsync(failed, HttpStatusCode.ServiceUnavailable, PaymentsController.ProcessorUnavailableCode);
        failed.Headers.RetryAfter.ShouldNotBeNull();
        (await ReadAsync<PaymentResponse>(await client.GetAsync($"/api/v1/payments/{payment.Id}", CancellationToken)))
            .Status.ShouldBe(PaymentStatus.Authorized);

        var retry = await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        (await ReadAsync<PaymentResponse>(retry)).Status.ShouldBe(PaymentStatus.Captured);
    }

    [Fact]
    public async Task A_concurrent_capture_and_void_cannot_both_win()
    {
        var client = await MerchantClientAsync(factory);
        var payment = await CreatePaymentAsync(client);

        var responses = await Task.WhenAll(
            client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken),
            client.PostAsync($"/api/v1/payments/{payment.Id}/void", null, CancellationToken));

        // Whatever the timing: one wins, the other gets a 409 (a conflict, or a payment no longer Authorized).
        var winner = responses.Where(response => response.StatusCode == HttpStatusCode.OK).ShouldHaveSingleItem();
        var loser = responses.Single(response => response != winner);
        loser.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadAsync<ProblemDetails>(loser)).Extensions["code"]?.ToString()
            .ShouldBeOneOf(DomainExceptionHandler.ConcurrencyConflictCode, DomainErrorCodes.InvalidPaymentTransition);
        var final = await ReadAsync<PaymentResponse>(await client.GetAsync($"/api/v1/payments/{payment.Id}", CancellationToken));
        final.Status.ShouldBe((await ReadAsync<PaymentResponse>(winner)).Status);
    }

    [Theory]
    [InlineData("capture")]
    [InlineData("void")]
    public async Task Another_merchants_payment_is_not_found(string operation)
    {
        var payment = await CreatePaymentAsync(await MerchantClientAsync(factory));
        var other = await MerchantClientAsync(factory);

        (await other.PostAsync($"/api/v1/payments/{payment.Id}/{operation}", null, CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.PostAsync($"/api/v1/payments/{Guid.NewGuid()}/{operation}", null, CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Capturing_needs_an_api_key() =>
        (await factory.CreateClient().PostAsync($"/api/v1/payments/{Guid.NewGuid()}/capture", null, CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json, CancellationToken))!;

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await ReadAsync<ProblemDetails>(response);
        problem.Extensions["code"]?.ToString().ShouldBe(code);
        problem.Extensions.ShouldContainKey("correlationId");
    }

    private static async Task<HttpClient> MerchantClientAsync(WebApplicationFactory<Program> api)
    {
        var client = api.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/merchants", new RegisterMerchantRequest("Capture Store"), CancellationToken);
        var merchant = (await response.Content.ReadFromJsonAsync<RegisteredMerchantResponse>(CancellationToken))!;
        client.DefaultRequestHeaders.Add(ApiKeyAuthentication.HeaderName, merchant.ApiKey);

        return client;
    }

    private static async Task<PaymentResponse> CreatePaymentAsync(HttpClient client, string token = "tok_approved")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments")
        {
            Content = JsonContent.Create(new CreatePaymentRequest(1050, Currency.USD, token), options: Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        return await ReadAsync<PaymentResponse>(response);
    }

    // Approves authorizations but never confirms a capture or a void, like a processor that is down.
    private sealed class UnconfirmingProcessor : IPaymentProcessor
    {
        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("No connection could be made.");

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
