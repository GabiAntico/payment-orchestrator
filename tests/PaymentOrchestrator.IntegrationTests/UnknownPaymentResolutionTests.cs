using System.Globalization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The job looks at every merchant's payments. The clock starts in 2010: after the expiry tests' payments
// (2001 to 2004), so neither job touches the other's, and long before any other test's payments, so this
// one never resolves theirs. The tests of this class run one at a time, each a year after the previous.
public class UnknownPaymentResolutionTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Start = new(2010, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_timeout_the_processor_did_authorize_becomes_authorized_from_when_its_attempt_started()
    {
        var time = new FakeTimeProvider(Start);
        await using var api = WithClock(time);
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync("tok_processor_timeout");
        payment.Status.ShouldBe(PaymentStatus.Unknown);

        // Too soon: the processor is not asked yet.
        await RunJobAsync(api);
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Unknown);

        time.Advance(PaymentService.ResolveUnknownAfter);
        (await RunJobAsync(api)).ShouldBeGreaterThanOrEqualTo(1);

        var resolved = await client.GetPaymentAsync(payment.Id);
        resolved.Status.ShouldBe(PaymentStatus.Authorized);
        resolved.StatusReason.ShouldBeNull();
        resolved.AuthorizedAt.ShouldBe(payment.Attempts[0].StartedAt);
        resolved.UpdatedAt.ShouldBe(time.GetUtcNow());
        (await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken)).EnsureSuccessStatusCode();

        // The merchant learns it from the events: it never asked.
        (await client.GetEventTypesAsync(payment.Id)).ShouldBe(["payment.unknown", "payment.authorized", "payment.captured"]);
    }

    [Fact]
    public async Task A_timeout_is_resolved_after_a_restart_from_the_processors_records()
    {
        var time = new FakeTimeProvider(Start.AddYears(6));
        Guid paymentId;
        HttpClient client;
        await using (var before = WithClock(time))
        {
            client = await before.MerchantClientAsync();
            paymentId = (await client.CreatePaymentAsync("tok_processor_timeout")).Id;
        }

        // A new host: new simulators, with nothing in memory. Their records are in the database (D-032).
        await using var after = WithClock(time);
        client = after.ClientAs(client);
        time.Advance(PaymentService.ResolveUnknownAfter);
        await RunJobAsync(after);

        (await client.GetPaymentAsync(paymentId)).Status.ShouldBe(PaymentStatus.Authorized);
    }

    [Fact]
    public async Task A_timeout_the_processor_never_processed_fails_once_its_not_found_can_be_believed()
    {
        var time = new FakeTimeProvider(Start.AddYears(1));
        await using var api = WithClock(time);
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync("tok_processor_timeout_not_processed");

        // "Not found" so soon after the attempt: the request may still reach the processor.
        time.Advance(PaymentService.ResolveUnknownAfter);
        await RunJobAsync(api);
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Unknown);

        time.Advance(PaymentService.NotFoundIsFinalAfter - PaymentService.ResolveUnknownAfter);
        await RunJobAsync(api);

        var resolved = await client.GetPaymentAsync(payment.Id);
        resolved.Status.ShouldBe(PaymentStatus.Failed);
        resolved.StatusReason.ShouldBe(PaymentService.NotProcessed);
    }

    [Fact]
    public async Task A_decline_found_by_the_status_query_declines_the_payment()
    {
        var time = new FakeTimeProvider(Start.AddYears(2));
        await using var api = WithClock(time, configure: services => services.UseOnlyProcessors(
            new TimingOutProcessor(_ => Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Declined, "insufficient_funds")))));
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        time.Advance(PaymentService.ResolveUnknownAfter);
        await RunJobAsync(api);

        var resolved = await client.GetPaymentAsync(payment.Id);
        resolved.Status.ShouldBe(PaymentStatus.Declined);
        resolved.StatusReason.ShouldBe("insufficient_funds");
    }

    [Fact]
    public async Task A_processor_that_cannot_tell_yet_leaves_the_payment_unknown_until_it_can()
    {
        var time = new FakeTimeProvider(Start.AddYears(3));
        var answers = new Queue<Func<Task<AuthorizationStatusResult>>>(
        [
            () => Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending)),
            () => throw new HttpRequestException("The processor's status endpoint is down."),
            () => Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Approved)),
        ]);
        await using var api = WithClock(time, configure: services => services.UseOnlyProcessors(
            new TimingOutProcessor(_ => answers.Dequeue()())));
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        for (var run = 0; run < 2; run++)
        {
            time.Advance(PaymentService.ResolveUnknownAfter);
            await RunJobAsync(api);
            (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Unknown);
        }

        time.Advance(PaymentService.ResolveUnknownAfter);
        await RunJobAsync(api);

        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Authorized);
        answers.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_processor_whose_circuit_is_open_is_not_asked()
    {
        var time = new FakeTimeProvider(Start.AddYears(4));
        var queries = 0;
        await using var api = WithClock(time, configure: services => services.UseOnlyProcessors(
            new TimingOutProcessor(_ =>
            {
                queries++;
                return Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Approved));
            })))
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("CircuitBreaker:Enabled", "true");
                builder.UseSetting("CircuitBreaker:FailureThreshold", "1");
                builder.UseSetting("CircuitBreaker:OpenDuration", "01:00:00");
            });
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync(); // The timeout opens the processor's circuit.

        time.Advance(PaymentService.ResolveUnknownAfter);
        await RunJobAsync(api);

        queries.ShouldBe(0);
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Unknown);

        time.Advance(TimeSpan.FromHours(1));
        await RunJobAsync(api);

        queries.ShouldBe(1);
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Authorized);
    }

    [Fact]
    public async Task Payments_that_keep_failing_do_not_block_the_ones_behind_them()
    {
        var time = new FakeTimeProvider(Start.AddYears(5));
        var failing = new FailingPayments();
        await using var api = WithClock(time, batchSize: 2, configure: failing.Decorate);
        var client = await api.MerchantClientAsync();
        var payments = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            payments.Add((await client.CreatePaymentAsync("tok_processor_timeout")).Id);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        // The two oldest fill the whole first page, and both fail.
        failing.Ids.UnionWith(payments.Take(2));
        time.Advance(PaymentService.ResolveUnknownAfter);
        (await RunJobAsync(api)).ShouldBeGreaterThanOrEqualTo(3);

        foreach (var id in payments.Take(2))
        {
            (await client.GetPaymentAsync(id)).Status.ShouldBe(PaymentStatus.Unknown);
        }

        foreach (var id in payments.Skip(2))
        {
            (await client.GetPaymentAsync(id)).Status.ShouldBe(PaymentStatus.Authorized);
        }
    }

    private WebApplicationFactory<Program> WithClock(
        FakeTimeProvider time, int batchSize = 100, Action<IServiceCollection>? configure = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("UnknownPaymentResolution:BatchSize", batchSize.ToString(CultureInfo.InvariantCulture));
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(time);
                configure?.Invoke(services);
            });
        });

    private static Task<int> RunJobAsync(WebApplicationFactory<Program> api) =>
        api.Services.GetRequiredService<UnknownPaymentResolutionJob>().RunOnceAsync(CancellationToken);

    // Every authorization times out; the status query says what the processor really did.
    private sealed class TimingOutProcessor(Func<Guid, Task<AuthorizationStatusResult>> status) : IPaymentProcessor
    {
        public ProcessorProfile Profile { get; } = TestProcessors.Profile(TestProcessors.DefaultProcessor);

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Timeout));

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            status(query.AuthorizationId);

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
