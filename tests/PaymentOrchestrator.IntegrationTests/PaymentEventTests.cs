using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class PaymentEventTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_status_change_of_a_payment_is_an_event_with_the_payment_after_it()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();
        (await RefundAsync(client, payment.Id, 300)).EnsureSuccessStatusCode();
        (await RefundAsync(client, payment.Id, 750)).EnsureSuccessStatusCode();

        var events = await EventsAsync(client, payment.Id);

        events.Select(paymentEvent => paymentEvent.Type)
            .ShouldBe(["payment.authorized", "payment.captured", "payment.partially_refunded", "payment.refunded"]);
        events.Select(paymentEvent => paymentEvent.Data.RefundedAmount).ShouldBe([0, 0, 300, 1050]);
        events.Select(paymentEvent => paymentEvent.Data.Status)
            .ShouldBe([PaymentStatus.Authorized, PaymentStatus.Captured, PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded]);
        events.ShouldAllBe(paymentEvent =>
            paymentEvent.Data.PaymentId == payment.Id
            && paymentEvent.Data.Amount == 1050
            && paymentEvent.Data.Currency == Currency.USD
            && paymentEvent.Data.Processor == TestProcessors.DefaultProcessor);
        events.Select(paymentEvent => paymentEvent.Id).Distinct().Count().ShouldBe(4);
        events.Select(paymentEvent => paymentEvent.Number).ShouldBe([1, 2, 3, 4]);
        events.Select(paymentEvent => paymentEvent.OccurredAt).ShouldBeInOrder();
    }

    [Fact]
    public async Task Changes_made_at_the_same_instant_are_listed_in_the_order_they_happened()
    {
        // The clock never moves: every event of the payment has the same timestamp.
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var api = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time)));
        var client = await api.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();
        for (var i = 0; i < 4; i++)
        {
            (await RefundAsync(client, payment.Id, 100)).EnsureSuccessStatusCode();
        }

        var events = await EventsAsync(client, payment.Id);

        events.Select(paymentEvent => paymentEvent.Data.RefundedAmount).ShouldBe([0, 0, 100, 200, 300, 400]);
        events.Select(paymentEvent => paymentEvent.Number).ShouldBe([1, 2, 3, 4, 5, 6]);
        events.Select(paymentEvent => paymentEvent.OccurredAt).Distinct().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_declined_payment_has_one_event_with_the_reason()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync("tok_declined_insufficient_funds");

        var declined = (await EventsAsync(client, payment.Id)).ShouldHaveSingleItem();

        declined.Type.ShouldBe("payment.declined");
        declined.Data.StatusReason.ShouldBe("insufficient_funds");
    }

    [Fact]
    public async Task Failing_over_is_not_a_status_change_only_its_result_is()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync("tok_alpha_unavailable");

        var authorized = (await EventsAsync(client, payment.Id)).ShouldHaveSingleItem();

        authorized.Type.ShouldBe("payment.authorized");
        authorized.Data.Processor.ShouldBe("charlie");
    }

    [Fact]
    public async Task A_capture_the_processor_did_not_confirm_has_no_event()
    {
        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.UseOnlyProcessors(new UnconfirmingProcessor())));
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        var capture = await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);

        capture.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await EventsAsync(client, payment.Id)).Select(paymentEvent => paymentEvent.Type).ShouldBe(["payment.authorized"]);
    }

    [Fact]
    public async Task A_save_that_fails_saves_no_event_and_keeps_it_new_on_the_payment()
    {
        var client = await factory.MerchantClientAsync();
        var created = await client.CreatePaymentAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>();
        var payment = await context.Set<Payment>().SingleAsync(candidate => candidate.Id == created.Id, CancellationToken);

        // Another request changes the payment after it was read: this save conflicts.
        await using (var other = factory.Services.CreateAsyncScope())
        {
            await other.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<Payment>()
                .Where(candidate => candidate.Id == created.Id)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        candidate => EF.Property<int>(candidate, "Version"),
                        candidate => EF.Property<int>(candidate, "Version") + 1),
                    CancellationToken);
        }

        payment.Void(DateTimeOffset.UtcNow);
        await Should.ThrowAsync<ConcurrencyConflictException>(
            () => ((IUnitOfWork)context).SaveChangesAsync(CancellationToken));

        context.ChangeTracker.Entries<PaymentEvent>().ShouldBeEmpty();
        payment.NewEvents.ShouldHaveSingleItem().Type.ShouldBe("payment.voided");
        (await EventsAsync(client, created.Id)).Select(paymentEvent => paymentEvent.Type).ShouldBe(["payment.authorized"]);
    }

    [Fact]
    public async Task A_saved_event_is_saved_once()
    {
        var client = await factory.MerchantClientAsync();
        var created = await client.CreatePaymentAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>();
        var payment = await context.Set<Payment>().SingleAsync(candidate => candidate.Id == created.Id, CancellationToken);

        payment.Void(DateTimeOffset.UtcNow);
        await ((IUnitOfWork)context).SaveChangesAsync(CancellationToken);
        payment.NewEvents.ShouldBeEmpty();
        await ((IUnitOfWork)context).SaveChangesAsync(CancellationToken);

        (await EventsAsync(client, created.Id)).Select(paymentEvent => paymentEvent.Type).ShouldBe(["payment.authorized", "payment.voided"]);
    }

    [Fact]
    public async Task Another_merchant_s_payment_has_no_events_to_show()
    {
        var owner = await factory.MerchantClientAsync();
        var payment = await owner.CreatePaymentAsync();
        var other = await factory.MerchantClientAsync();

        (await other.GetAsync($"/api/v1/payments/{payment.Id}/events", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await owner.GetAsync($"/api/v1/payments/{Guid.NewGuid()}/events", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task<List<PaymentEventPayload>> EventsAsync(HttpClient client, Guid paymentId)
    {
        var response = await client.GetAsync($"/api/v1/payments/{paymentId}/events", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadAsync<List<PaymentEventPayload>>();
    }

    private static Task<HttpResponseMessage> RefundAsync(HttpClient client, Guid paymentId, long amount)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{paymentId}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(amount, Currency.USD), options: PaymentApi.Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        return client.SendAsync(request, CancellationToken);
    }

    // Approves every authorization, and never confirms a capture.
    private sealed class UnconfirmingProcessor : IPaymentProcessor
    {
        public ProcessorProfile Profile { get; } = TestProcessors.Profile(TestProcessors.DefaultProcessor);

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));
    }
}
