using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Errors;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class RefundTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Partial_refunds_add_up_until_the_payment_is_refunded()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();

        var first = await RefundAsync(client, payment.Id, 300);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var partial = await first.ReadAsync<RefundResponse>();
        partial.Amount.ShouldBe(300);
        partial.PaymentStatus.ShouldBe(PaymentStatus.PartiallyRefunded);
        partial.PaymentRefundedAmount.ShouldBe(300);
        first.Headers.Location!.ToString().ShouldEndWith($"/api/v1/payments/{payment.Id}/refunds/{partial.Id}");
        (await (await client.GetAsync(first.Headers.Location, CancellationToken)).ReadAsync<RefundResponse>()).ShouldBe(partial);

        var rest = await (await RefundAsync(client, payment.Id, 750)).ReadAsync<RefundResponse>();

        rest.PaymentStatus.ShouldBe(PaymentStatus.Refunded);
        rest.PaymentRefundedAmount.ShouldBe(1050);
        var refunded = await client.GetPaymentAsync(payment.Id);
        refunded.Status.ShouldBe(PaymentStatus.Refunded);
        refunded.RefundedAmount.ShouldBe(1050);

        // The payment lists its refunds, oldest first.
        refunded.Refunds.Select(refund => (refund.Id, refund.Amount, refund.Currency)).ShouldBe(
            [(partial.Id, 300L, Currency.USD), (rest.Id, 750L, Currency.USD)]);
    }

    [Fact]
    public async Task Refunds_never_exceed_the_captured_amount()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();

        await (await RefundAsync(client, payment.Id, 1051))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, DomainErrorCodes.RefundExceedsCapturedAmount);
        (await RefundAsync(client, payment.Id, 300)).EnsureSuccessStatusCode();
        await (await RefundAsync(client, payment.Id, 751))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, DomainErrorCodes.RefundExceedsCapturedAmount);

        (await client.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(300);
    }

    [Fact]
    public async Task A_refund_must_be_in_the_payment_currency()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();

        var response = await RefundAsync(client, payment.Id, 300, Currency.ARS);

        await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, DomainErrorCodes.CurrencyMismatch);
    }

    [Fact]
    public async Task Only_a_captured_payment_can_be_refunded()
    {
        var client = await factory.MerchantClientAsync();
        var authorized = await client.CreatePaymentAsync();

        var response = await RefundAsync(client, authorized.Id, 300);

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, DomainErrorCodes.InvalidPaymentTransition);
    }

    [Fact]
    public async Task A_retry_with_the_same_key_returns_the_same_refund_and_refunds_once()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();
        var key = Guid.NewGuid().ToString();
        var first = await (await RefundAsync(client, payment.Id, 300, key: key)).ReadAsync<RefundResponse>();

        var retry = await RefundAsync(client, payment.Id, 300, key: key);

        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.GetValues(PaymentsController.IdempotentReplayedHeader).ShouldBe(["true"]);
        (await retry.ReadAsync<RefundResponse>()).Id.ShouldBe(first.Id);
        (await client.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(300);
    }

    [Fact]
    public async Task A_key_cannot_be_reused_for_a_different_refund_or_after_creating_a_payment()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();
        var key = Guid.NewGuid().ToString();
        (await RefundAsync(client, payment.Id, 300, key: key)).EnsureSuccessStatusCode();

        await (await RefundAsync(client, payment.Id, 400, key: key))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, PaymentsController.KeyReusedCode);

        var paymentKey = Guid.NewGuid().ToString();
        var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments")
        {
            Content = JsonContent.Create(new CreatePaymentRequest(1050, Currency.USD, "tok_approved"), options: PaymentApi.Json),
        };
        create.Headers.Add(PaymentsController.IdempotencyKeyHeader, paymentKey);
        (await client.SendAsync(create, CancellationToken)).EnsureSuccessStatusCode();

        await (await RefundAsync(client, payment.Id, 300, key: paymentKey))
            .ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, PaymentsController.KeyReusedCode);
        (await client.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(300);
    }

    [Fact]
    public async Task When_the_processor_does_not_confirm_nothing_changes_and_a_retry_works()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();
        await using var unavailable = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.UseOnlyProcessors(new UnconfirmedRefundProcessor())));
        var sameMerchantOnUnavailable = unavailable.CreateClient();
        sameMerchantOnUnavailable.DefaultRequestHeaders.Add(
            ApiKeyAuthentication.HeaderName, client.DefaultRequestHeaders.GetValues(ApiKeyAuthentication.HeaderName));
        var key = Guid.NewGuid().ToString();

        var failed = await RefundAsync(sameMerchantOnUnavailable, payment.Id, 300, key: key);

        await failed.ShouldBeProblemAsync(HttpStatusCode.ServiceUnavailable, PaymentsController.ProcessorUnavailableCode);
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Captured);

        var retry = await RefundAsync(client, payment.Id, 300, key: key);

        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.Contains(PaymentsController.IdempotentReplayedHeader).ShouldBeFalse();
        (await client.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(300);
    }

    [Fact]
    public async Task Concurrent_refunds_cannot_add_up_to_more_than_the_captured_amount()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();

        // Each one alone fits in the 10.50 captured; together they would not.
        var responses = await Task.WhenAll(RefundAsync(client, payment.Id, 600), RefundAsync(client, payment.Id, 600));

        responses.Where(response => response.StatusCode == HttpStatusCode.Created).ShouldHaveSingleItem();
        var loser = responses.Single(response => response.StatusCode != HttpStatusCode.Created);
        (await loser.ReadAsync<ProblemDetails>()).Extensions["code"]?.ToString()
            .ShouldBeOneOf(DomainExceptionHandler.ConcurrencyConflictCode, DomainErrorCodes.RefundExceedsCapturedAmount);
        (await client.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(600);
    }

    [Fact]
    public async Task Another_merchants_payment_and_refunds_are_not_found()
    {
        var owner = await factory.MerchantClientAsync();
        var payment = await owner.CapturedPaymentAsync();
        var refund = await (await RefundAsync(owner, payment.Id, 300)).ReadAsync<RefundResponse>();
        var other = await factory.MerchantClientAsync();

        (await RefundAsync(other, payment.Id, 300)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetAsync($"/api/v1/payments/{payment.Id}/refunds/{refund.Id}", CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await owner.GetAsync($"/api/v1/payments/{payment.Id}/refunds/{Guid.NewGuid()}", CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(0, "some-key")]
    [InlineData(300, null)]
    [InlineData(300, "a key with spaces")]
    public async Task Invalid_refund_requests_are_rejected(long amount, string? key)
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{payment.Id}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(amount, Currency.USD), options: PaymentApi.Json),
        };
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation(PaymentsController.IdempotencyKeyHeader, key);
        }

        var response = await client.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(0);
    }

    private static Task<HttpResponseMessage> RefundAsync(
        HttpClient client, Guid paymentId, long amount, Currency currency = Currency.USD, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{paymentId}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(amount, currency), options: PaymentApi.Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, key ?? Guid.NewGuid().ToString());

        return client.SendAsync(request, CancellationToken);
    }

    // Approves and captures, but never confirms a refund, like a processor that goes down.
    private sealed class UnconfirmedRefundProcessor : IPaymentProcessor
    {
        // Stands in for the processor that authorized the payment.
        public ProcessorProfile Profile { get; } = TestProcessors.Profile(TestProcessors.DefaultProcessor);

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
