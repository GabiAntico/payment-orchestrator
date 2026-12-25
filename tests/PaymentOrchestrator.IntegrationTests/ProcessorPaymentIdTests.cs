using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// A processor may have its own id for a payment, and want later operations to name it (D-057).
public class ProcessorPaymentIdTests(ApiFactory factory)
{
    private const string OwnId = "ORD01J49MMW3SSBK5PSV3DFR32959";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_processors_own_id_is_shown_and_sent_with_every_later_operation()
    {
        var processor = new IdentifyingProcessor(new(AuthorizationOutcome.Approved, ProcessorPaymentId: OwnId));
        await using var api = WithProcessor(processor);
        await using var panel = new PanelFactory(api);
        var (browser, client) = await panel.SignedUpAsync(api);

        var captured = await client.CapturedPaymentAsync();
        var voided = await client.CreatePaymentAsync();
        (await client.PostAsync($"/api/v1/payments/{voided.Id}/void", null, CancellationToken)).EnsureSuccessStatusCode();
        using var refund = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{captured.Id}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(300, Currency.USD), options: PaymentApi.Json),
        };
        refund.Headers.Add(PaymentsController.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        (await client.SendAsync(refund, CancellationToken)).EnsureSuccessStatusCode();

        captured.Attempts.ShouldHaveSingleItem().ProcessorPaymentId.ShouldBe(OwnId);
        processor.Operations.ShouldBe([("capture", OwnId), ("void", OwnId), ("refund", OwnId)]);
        (await browser.ReadPageAsync($"/payments/{captured.Id}")).ShouldContain($"<code>{OwnId}</code>");
    }

    [Theory]
    [InlineData(null)] // The answer was lost: the processor is asked by the attempt's id and time.
    [InlineData(OwnId)] // It answered with an id, but not with an outcome.
    public async Task An_unknown_payment_gets_its_id_from_the_status_query(string? knownId)
    {
        // Years no other test uses: the job looks at every merchant's payments.
        var time = new FakeTimeProvider(new DateTimeOffset(knownId is null ? 2008 : 2009, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var processor = new IdentifyingProcessor(
            new(AuthorizationOutcome.Timeout, ProcessorPaymentId: knownId),
            new(AuthorizationStatus.Approved, ProcessorPaymentId: OwnId));
        await using var api = WithProcessor(processor, time);
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();
        payment.Status.ShouldBe(PaymentStatus.Unknown);
        payment.Attempts.ShouldHaveSingleItem().ProcessorPaymentId.ShouldBe(knownId);

        time.Advance(PaymentService.ResolveUnknownAfter);
        await api.Services.GetRequiredService<UnknownPaymentResolutionJob>().RunOnceAsync(CancellationToken);

        var query = processor.Queries.ShouldHaveSingleItem();
        query.ProcessorPaymentId.ShouldBe(knownId);
        query.RequestedAt.ShouldBe(payment.Attempts[0].StartedAt);
        var resolved = await client.GetPaymentAsync(payment.Id);
        resolved.Status.ShouldBe(PaymentStatus.Authorized);
        resolved.Attempts.ShouldHaveSingleItem().ProcessorPaymentId.ShouldBe(OwnId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("an-id-longer-than-the-sixty-four-characters-the-orchestrator-saves")]
    public async Task An_id_that_cannot_be_saved_never_loses_the_answer(string id)
    {
        await using var api = WithProcessor(new IdentifyingProcessor(new(AuthorizationOutcome.Approved, ProcessorPaymentId: id)));
        var client = await api.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync();

        payment.Status.ShouldBe(PaymentStatus.Authorized);
        payment.Attempts.ShouldHaveSingleItem().ProcessorPaymentId.ShouldBeNull();
    }

    private WebApplicationFactory<Program> WithProcessor(IPaymentProcessor processor, TimeProvider? time = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.UseOnlyProcessors(processor);
            if (time is not null)
            {
                services.AddSingleton(time);
            }
        }));

    // Gives these answers, and keeps the ids it was asked with.
    private sealed class IdentifyingProcessor(AuthorizationResult answer, AuthorizationStatusResult? status = null) : IPaymentProcessor
    {
        public List<(string Operation, string? Id)> Operations { get; } = [];

        public List<AuthorizationQuery> Queries { get; } = [];

        public ProcessorProfile Profile { get; } = TestProcessors.Profile("identifying");

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(answer);

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            Confirm("capture", request.ProcessorPaymentId);

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) =>
            Confirm("void", request.ProcessorPaymentId);

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) =>
            Confirm("refund", request.ProcessorPaymentId);

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            return Task.FromResult(status ?? new AuthorizationStatusResult(AuthorizationStatus.Pending));
        }

        private Task<bool> Confirm(string operation, string? id)
        {
            Operations.Add((operation, id));
            return Task.FromResult(true);
        }
    }
}
