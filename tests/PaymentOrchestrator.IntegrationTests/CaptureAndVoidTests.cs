using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Errors;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class CaptureAndVoidTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_authorized_payment_can_be_captured()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        var response = await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var captured = await response.ReadAsync<PaymentResponse>();
        captured.Status.ShouldBe(PaymentStatus.Captured);
        captured.CapturedAt.ShouldNotBeNull();
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Captured);
    }

    [Fact]
    public async Task An_authorized_payment_can_be_voided()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        var response = await client.PostAsync($"/api/v1/payments/{payment.Id}/void", null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.ReadAsync<PaymentResponse>()).Status.ShouldBe(PaymentStatus.Voided);
    }

    [Theory]
    [InlineData("tok_approved", "capture", "capture")]
    [InlineData("tok_approved", "capture", "void")]
    [InlineData("tok_approved", "void", "capture")]
    [InlineData("tok_declined_insufficient_funds", null, "capture")]
    [InlineData("tok_processor_timeout", null, "void")]
    public async Task Only_an_authorized_payment_can_be_captured_or_voided(string token, string? first, string then)
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync(token);
        if (first is not null)
        {
            (await client.PostAsync($"/api/v1/payments/{payment.Id}/{first}", null, CancellationToken)).EnsureSuccessStatusCode();
        }

        var response = await client.PostAsync($"/api/v1/payments/{payment.Id}/{then}", null, CancellationToken);

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, DomainErrorCodes.InvalidPaymentTransition);
    }

    [Fact]
    public async Task An_expired_authorization_cannot_be_captured()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var api = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time)));
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        time.Advance(Payment.DefaultAuthorizationLifetime);
        var response = await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, DomainErrorCodes.AuthorizationExpired);
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Authorized);
    }

    [Fact]
    public async Task When_the_processor_does_not_confirm_nothing_changes_and_a_retry_works()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();
        await using var unavailable = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.UseOnlyProcessors(new UnconfirmingProcessor())));
        var sameMerchantOnUnavailable = unavailable.CreateClient();
        sameMerchantOnUnavailable.DefaultRequestHeaders.Add(
            ApiKeyAuthentication.HeaderName, client.DefaultRequestHeaders.GetValues(ApiKeyAuthentication.HeaderName));

        var failed = await sameMerchantOnUnavailable.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        await failed.ShouldBeProblemAsync(HttpStatusCode.ServiceUnavailable, PaymentsController.ProcessorUnavailableCode);
        failed.Headers.RetryAfter.ShouldNotBeNull();
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Authorized);

        var retry = await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        (await retry.ReadAsync<PaymentResponse>()).Status.ShouldBe(PaymentStatus.Captured);
    }

    [Fact]
    public async Task A_concurrent_capture_and_void_cannot_both_win()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        var responses = await Task.WhenAll(
            client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken),
            client.PostAsync($"/api/v1/payments/{payment.Id}/void", null, CancellationToken));

        // Whatever the timing: one wins, the other gets a 409 (a conflict, or a payment no longer Authorized).
        var winner = responses.Where(response => response.StatusCode == HttpStatusCode.OK).ShouldHaveSingleItem();
        var loser = responses.Single(response => response != winner);
        loser.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await loser.ReadAsync<ProblemDetails>()).Extensions["code"]?.ToString()
            .ShouldBeOneOf(DomainExceptionHandler.ConcurrencyConflictCode, DomainErrorCodes.InvalidPaymentTransition);
        var final = await client.GetPaymentAsync(payment.Id);
        final.Status.ShouldBe((await winner.ReadAsync<PaymentResponse>()).Status);
    }

    [Theory]
    [InlineData("capture")]
    [InlineData("void")]
    public async Task Another_merchants_payment_is_not_found(string operation)
    {
        var payment = await (await factory.MerchantClientAsync()).CreatePaymentAsync();
        var other = await factory.MerchantClientAsync();

        (await other.PostAsync($"/api/v1/payments/{payment.Id}/{operation}", null, CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.PostAsync($"/api/v1/payments/{Guid.NewGuid()}/{operation}", null, CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Capturing_needs_an_api_key() =>
        (await factory.CreateClient().PostAsync($"/api/v1/payments/{Guid.NewGuid()}/capture", null, CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);


    // Approves authorizations but never confirms a capture or a void, like a processor that is down.
    private sealed class UnconfirmingProcessor : IPaymentProcessor
    {
        // Stands in for the processor that authorized the payment.
        public ProcessorProfile Profile { get; } = TestProcessors.Profile(TestProcessors.DefaultProcessor);

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("No connection could be made.");

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
