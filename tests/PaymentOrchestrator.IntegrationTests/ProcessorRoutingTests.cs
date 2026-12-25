using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Api.Processors;
using PaymentOrchestrator.Api.Routing;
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
        cheapUsdOnly.Calls.Select(call => call.Operation).ShouldBe(["authorize"]);
        pricey.Calls.Select(call => call.Operation).ShouldBe(["authorize"]);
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

        // Each later operation names the authorization by the id the processor approved it with.
        cheaper.Calls.ShouldBeEmpty();
        var (captured, voided) = (original.Calls[0].Authorization, original.Calls[1].Authorization);
        original.Calls.ShouldBe(
        [
            new("authorize", captured),
            new("authorize", voided),
            new("capture", captured),
            new("void", voided),
            new("refund", captured),
        ]);
        captured.ShouldNotBe(voided);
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

    [Fact]
    public async Task A_token_of_one_processor_is_only_sent_to_it()
    {
        var own = new RecordingProcessor(TestProcessors.OwnTokensProfile());
        var cheap = new RecordingProcessor(TestProcessors.Profile("cheap"));
        await using var api = WithProcessors(cheap, own);
        var client = await api.MerchantClientAsync();

        var ownPayment = await client.CreatePaymentAsync("own:visa:abc123", Currency.ARS);
        var otherPayment = await client.CreatePaymentAsync("tok_approved", Currency.ARS);

        ownPayment.Processor.ShouldBe("own-form");
        ownPayment.Status.ShouldBe(PaymentStatus.Authorized);
        otherPayment.Processor.ShouldBe("cheap");
        own.Calls.Count.ShouldBe(1);
        cheap.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_token_whose_processor_is_not_configured_is_never_approved_by_a_simulated_one()
    {
        var client = await factory.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync("own:visa:abc123", Currency.ARS);

        payment.Status.ShouldBe(PaymentStatus.Failed);
        payment.StatusReason.ShouldBe(PaymentService.NoProcessorAvailable);
        payment.Attempts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_processor_that_takes_only_its_own_tokens_is_listed_but_no_rule_can_name_it()
    {
        await using var api = WithProcessors(
            new RecordingProcessor(TestProcessors.Profile("cheap")), new RecordingProcessor(TestProcessors.OwnTokensProfile()));
        var client = await api.MerchantClientAsync();

        var processors = await (await client.GetAsync("/api/v1/processors", CancellationToken)).ReadAsync<List<ProcessorResponse>>();
        var rule = await client.PutAsJsonAsync(
            "/api/v1/routing-rules",
            new ReplaceRoutingRulesRequest([new(Currency.ARS, null, null, ["cheap", "own-form"])]),
            PaymentApi.Json,
            CancellationToken);

        processors.Select(processor => (processor.Name, processor.TakesOnlyOwnTokens, processor.FeeBasisPoints))
            .ShouldBe([("cheap", false, 100), ("own-form", true, null)]);
        await rule.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, DomainErrorCodes.ProcessorTakesOnlyItsOwnTokens);
    }

    [Fact]
    public async Task The_panel_shows_it_without_offering_it_for_a_rule()
    {
        await using var api = WithProcessors(
            new RecordingProcessor(TestProcessors.Profile("cheap")), new RecordingProcessor(TestProcessors.OwnTokensProfile()));
        await using var panel = new PanelFactory(api);
        var (browser, _) = await panel.SignedUpAsync(api);

        var opened = await browser.ReadPageAsync("/routing");
        var editing = await (await browser.SubmitAsync(
            "/routing", new Dictionary<string, string> { ["Input.Action"] = "add" })).Content.ReadAsStringAsync(CancellationToken);

        opened.ShouldContain("<tr data-processor=\"own-form\">");
        opened.ShouldContain("own card form only");
        editing.ShouldContain("<option value=\"cheap\"");
        editing.ShouldNotContain("<option value=\"own-form\"");
    }

    private WebApplicationFactory<Program> WithProcessors(params IPaymentProcessor[] processors) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.UseOnlyProcessors(processors)));

    private sealed record Call(string Operation, Guid Authorization);

    // Approves and confirms everything, and records each call it gets, in order.
    private sealed class RecordingProcessor(ProcessorProfile profile) : IPaymentProcessor
    {
        private readonly ConcurrentQueue<Call> calls = new();

        public ProcessorProfile Profile => profile;

        public IReadOnlyList<Call> Calls => [.. calls];

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken)
        {
            calls.Enqueue(new("authorize", request.AttemptId));
            return Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));
        }

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            Record(new("capture", request.AuthorizationId));

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            Record(new("void", request.AuthorizationId));

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) =>
            Record(new("refund", request.AuthorizationId));

        private Task<bool> Record(Call call)
        {
            calls.Enqueue(call);
            return Task.FromResult(true);
        }
    }
}
