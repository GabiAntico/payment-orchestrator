using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Api.Processors;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class ProcessorRoutingTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_simulated_processors_are_listed_with_their_currencies_and_fees()
    {
        var client = await factory.MerchantClientAsync();

        var processors = await (await client.GetAsync("/api/v1/processors", CancellationToken)).ReadAsync<List<ProcessorResponse>>();

        processors.Select(processor => processor.Name).ShouldBe(["alpha", "bravo", "charlie"]);
        var bravo = processors[1];
        bravo.Currencies.ShouldBe([Currency.ARS, Currency.USD]);
        bravo.FeeBasisPoints.ShouldBe(290);
        bravo.FixedFees.ShouldContain(new FixedFeeResponse(30, Currency.USD));
        processors[2].Currencies.ShouldBe([Currency.USD]);
        (await factory.CreateClient().GetAsync("/api/v1/processors", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Without_rules_a_payment_goes_to_the_cheapest_processor_that_accepts_its_currency()
    {
        var cheapUsdOnly = new RecordingProcessor(TestProcessors.Profile("cheap", feeBasisPoints: 100, Currency.USD));
        var pricey = new RecordingProcessor(TestProcessors.Profile("pricey", feeBasisPoints: 300));
        await using var api = WithProcessors(cheapUsdOnly, pricey);
        var client = await api.MerchantClientAsync();

        var usd = await client.CreatePaymentAsync(currency: Currency.USD);
        var ars = await client.CreatePaymentAsync(currency: Currency.ARS);

        usd.Processor.ShouldBe("cheap");
        ars.Processor.ShouldBe("pricey");
        cheapUsdOnly.Calls.ShouldBe([$"authorize {usd.Id}"]);
        pricey.Calls.ShouldBe([$"authorize {ars.Id}"]);
    }

    [Fact]
    public async Task By_default_the_simulated_alpha_gets_both_currencies()
    {
        var client = await factory.MerchantClientAsync();

        (await client.CreatePaymentAsync(currency: Currency.USD)).Processor.ShouldBe("alpha");
        (await client.CreatePaymentAsync(currency: Currency.ARS)).Processor.ShouldBe("alpha");
    }

    [Fact]
    public async Task Capture_void_and_refund_go_to_the_processor_that_authorized_the_payment()
    {
        var original = new RecordingProcessor(TestProcessors.Profile("original", feeBasisPoints: 300));
        await using var before = WithProcessors(original);
        var client = await before.MerchantClientAsync();
        var toCapture = await client.CreatePaymentAsync();
        var toVoid = await client.CreatePaymentAsync();

        // Later a cheaper processor is added: new payments would go to it, but these stay with theirs.
        var cheaper = new RecordingProcessor(TestProcessors.Profile("cheaper", feeBasisPoints: 100));
        await using var after = WithProcessors(cheaper, original);
        var sameMerchant = after.ClientAs(client);
        (await sameMerchant.PostAsync($"/api/v1/payments/{toCapture.Id}/capture", null, CancellationToken)).EnsureSuccessStatusCode();
        (await sameMerchant.PostAsync($"/api/v1/payments/{toVoid.Id}/void", null, CancellationToken)).EnsureSuccessStatusCode();
        var refund = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{toCapture.Id}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(300, Currency.USD), options: PaymentApi.Json),
        };
        refund.Headers.Add(PaymentsController.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        (await sameMerchant.SendAsync(refund, CancellationToken)).EnsureSuccessStatusCode();

        cheaper.Calls.ShouldBeEmpty();
        original.Calls.ShouldBe(
        [
            $"authorize {toCapture.Id}",
            $"authorize {toVoid.Id}",
            $"capture {toCapture.Id}",
            $"void {toVoid.Id}",
            $"refund {toCapture.Id}",
        ]);
    }

    [Fact]
    public async Task A_payment_no_processor_accepts_fails_without_calling_any()
    {
        var usdOnly = new RecordingProcessor(TestProcessors.Profile("usd-only", Currency.USD));
        await using var api = WithProcessors(usdOnly);
        var client = await api.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync(currency: Currency.ARS);

        payment.Status.ShouldBe(PaymentStatus.Failed);
        payment.StatusReason.ShouldBe(PaymentService.NoProcessorAvailable);
        payment.Processor.ShouldBeNull();
        usdOnly.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_payment_whose_processor_is_no_longer_configured_cannot_change()
    {
        var removed = new RecordingProcessor(TestProcessors.Profile("removed"));
        await using var before = WithProcessors(removed);
        var client = await before.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();
        await using var after = WithProcessors(new RecordingProcessor(TestProcessors.Profile("other")));
        var sameMerchant = after.ClientAs(client);

        var capture = await sameMerchant.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        await capture.ShouldBeProblemAsync(HttpStatusCode.ServiceUnavailable, PaymentsController.ProcessorUnavailableCode);
        (await sameMerchant.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Authorized);
    }

    private WebApplicationFactory<Program> WithProcessors(params IPaymentProcessor[] processors) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.UseOnlyProcessors(processors)));

    // Approves and confirms everything, and records each call it gets, in order.
    private sealed class RecordingProcessor(ProcessorProfile profile) : IPaymentProcessor
    {
        private readonly ConcurrentQueue<string> calls = new();

        public ProcessorProfile Profile => profile;

        public IReadOnlyList<string> Calls => [.. calls];

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken)
        {
            calls.Enqueue($"authorize {request.IdempotencyKey}");
            return Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));
        }

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            Record($"capture {request.PaymentId}");

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            Record($"void {request.PaymentId}");

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) =>
            Record($"refund {request.PaymentId}");

        private Task<bool> Record(string call)
        {
            calls.Enqueue(call);
            return Task.FromResult(true);
        }
    }
}
