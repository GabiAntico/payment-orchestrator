using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Merchants;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>Processors that misbehave, as real ones can: nothing they do may lose the payment.</summary>
public class ProcessorFailureTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_failed_processor_call_leaves_the_payment_unknown_and_the_key_usable()
    {
        await using var api = WithProcessor(new FailingProcessor());
        var client = await MerchantClientAsync(api);
        var key = Guid.NewGuid().ToString();

        var first = await CreateAsync(client, key);
        var retry = await CreateAsync(client, key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var payment = (await first.Content.ReadFromJsonAsync<PaymentResponse>(Json, CancellationToken))!;
        payment.Status.ShouldBe(PaymentStatus.Unknown);
        payment.StatusReason.ShouldBe(PaymentService.ProcessorError);

        // The key is completed, not stuck in use: the retry gets the same payment, not a 409.
        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.GetValues(PaymentsController.IdempotentReplayedHeader).ShouldBe(["true"]);
        (await retry.Content.ReadFromJsonAsync<PaymentResponse>(Json, CancellationToken))!.Id.ShouldBe(payment.Id);
    }

    [Fact]
    public async Task A_processor_that_does_not_answer_in_time_leaves_the_payment_unknown()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var processor = new SilentProcessor();
        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.UseOnlyProcessors(processor);
            services.AddSingleton<TimeProvider>(time);
        }));
        var client = await MerchantClientAsync(api);

        var pending = CreateAsync(client, Guid.NewGuid().ToString());
        await processor.Called.Task.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken);
        time.Advance(PaymentService.ProcessorCallTimeout);
        var response = await pending;

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var payment = (await response.Content.ReadFromJsonAsync<PaymentResponse>(Json, CancellationToken))!;
        payment.Status.ShouldBe(PaymentStatus.Unknown);
        payment.StatusReason.ShouldBe(PaymentService.ProcessorTimeout);
    }

    [Theory]
    [InlineData(null, "declined")]
    [InlineData("  ", "declined")]
    [InlineData("do_not_honor", "do_not_honor")]
    public async Task A_decline_keeps_a_usable_reason(string? reason, string expected)
    {
        var payment = await CreateDeclinedAsync(reason);

        payment.Status.ShouldBe(PaymentStatus.Declined);
        payment.StatusReason.ShouldBe(expected);
    }

    [Fact]
    public async Task A_decline_reason_too_long_to_store_is_truncated()
    {
        var reason = new string('r', Payment.MaxStatusReasonLength + 50);

        var payment = await CreateDeclinedAsync(reason);

        payment.Status.ShouldBe(PaymentStatus.Declined);
        payment.StatusReason.ShouldBe(reason[..Payment.MaxStatusReasonLength]);
    }

    [Fact]
    public async Task An_answer_the_orchestrator_does_not_understand_leaves_the_payment_unknown()
    {
        await using var api = WithProcessor(new AnsweringProcessor(new AuthorizationResult((AuthorizationOutcome)99)));

        var response = await CreateAsync(await MerchantClientAsync(api), Guid.NewGuid().ToString());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var payment = (await response.Content.ReadFromJsonAsync<PaymentResponse>(Json, CancellationToken))!;
        payment.Status.ShouldBe(PaymentStatus.Unknown);
        payment.StatusReason.ShouldBe(PaymentService.ProcessorError);
    }

    private async Task<PaymentResponse> CreateDeclinedAsync(string? reason)
    {
        await using var api = WithProcessor(new AnsweringProcessor(new AuthorizationResult(AuthorizationOutcome.Declined, reason)));
        var response = await CreateAsync(await MerchantClientAsync(api), Guid.NewGuid().ToString());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<PaymentResponse>(Json, CancellationToken))!;
    }

    private WebApplicationFactory<Program> WithProcessor(IPaymentProcessor processor) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.UseOnlyProcessors(processor)));

    private static async Task<HttpClient> MerchantClientAsync(WebApplicationFactory<Program> api)
    {
        var client = api.CreateClient();
        var registered = await (await client.PostAsJsonAsync(
                "/api/v1/merchants", new RegisterMerchantRequest("Misbehaving Processor Store"), CancellationToken))
            .Content.ReadFromJsonAsync<RegisteredMerchantResponse>(CancellationToken);
        client.DefaultRequestHeaders.Add(ApiKeyAuthentication.HeaderName, registered!.ApiKey);

        return client;
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments")
        {
            Content = JsonContent.Create(new CreatePaymentRequest(1050, Currency.USD, "tok_approved"), options: Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, key);

        return client.SendAsync(request, CancellationToken);
    }

    private sealed class FailingProcessor : IPaymentProcessor
    {
        public ProcessorProfile Profile { get; } = TestProcessors.Profile("test");

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("The connection was reset after the request was sent.");

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("The connection was reset after the request was sent.");

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("The connection was reset after the request was sent.");

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("The connection was reset after the request was sent.");
    }

    // Never answers and ignores the cancellation, like a stuck connection.
    private sealed class SilentProcessor : IPaymentProcessor
    {
        public ProcessorProfile Profile { get; } = TestProcessors.Profile("test");

        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken)
        {
            Called.TrySetResult();
            return new TaskCompletionSource<AuthorizationResult>().Task;
        }

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            new TaskCompletionSource<bool>().Task;

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            new TaskCompletionSource<bool>().Task;

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) =>
            new TaskCompletionSource<bool>().Task;
    }

    private sealed class AnsweringProcessor(AuthorizationResult result) : IPaymentProcessor
    {
        public ProcessorProfile Profile { get; } = TestProcessors.Profile("test");

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(result);

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
