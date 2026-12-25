using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Api.Processors;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// Each test runs an API of its own with the breaker on, so its circuits are its own. On the simulated
// processors a USD payment's route is alpha, charlie, bravo.
public class CircuitBreakerTests(ApiFactory factory)
{
    private static readonly TimeSpan OpenDuration = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_processor_that_keeps_failing_is_skipped_then_tried_again_after_a_while()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var api = WithBreaker(time, threshold: 2);
        var client = await api.MerchantClientAsync();
        await client.CreatePaymentAsync("tok_alpha_unavailable");
        await client.CreatePaymentAsync("tok_alpha_unavailable");

        var skipping = await client.CreatePaymentAsync();

        skipping.Status.ShouldBe(PaymentStatus.Authorized);
        Describe(skipping).ShouldBe(["1 charlie Approved"]);
        (await CircuitOf(client, "alpha")).ShouldBe(CircuitState.Open);

        time.Advance(OpenDuration);
        (await CircuitOf(client, "alpha")).ShouldBe(CircuitState.HalfOpen);
        var trial = await client.CreatePaymentAsync();

        Describe(trial).ShouldBe(["1 alpha Approved"]);
        (await CircuitOf(client, "alpha")).ShouldBe(CircuitState.Closed);
    }

    [Fact]
    public async Task When_every_circuit_is_open_the_payment_fails_without_calling_any_processor()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var api = WithBreaker(time, threshold: 1);
        var client = await api.MerchantClientAsync();
        await client.CreatePaymentAsync("tok_processor_unavailable"); // alpha, charlie and bravo each fail once.

        var payment = await client.CreatePaymentAsync();

        payment.Status.ShouldBe(PaymentStatus.Failed);
        payment.StatusReason.ShouldBe(PaymentService.NoProcessorAvailable);
        payment.Attempts.ShouldBeEmpty();
        payment.Processor.ShouldBeNull();
    }

    [Fact]
    public async Task Declines_and_timeouts_are_told_apart_declines_do_not_open_a_circuit()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var api = WithBreaker(time, threshold: 2);
        var client = await api.MerchantClientAsync();
        await client.CreatePaymentAsync("tok_declined_insufficient_funds");
        await client.CreatePaymentAsync("tok_declined_card_blocked");

        (await client.CreatePaymentAsync()).Processor.ShouldBe("alpha");

        await client.CreatePaymentAsync("tok_alpha_timeout");
        await client.CreatePaymentAsync("tok_alpha_timeout");

        (await CircuitOf(client, "alpha")).ShouldBe(CircuitState.Open);
        (await client.CreatePaymentAsync()).Processor.ShouldBe("charlie");
    }

    [Fact]
    public async Task By_default_the_simulated_processors_show_closed_circuits()
    {
        await using var api = WithBreaker(new FakeTimeProvider(DateTimeOffset.UtcNow), threshold: 5);
        var client = await api.MerchantClientAsync();

        var processors = await (await client.GetAsync("/api/v1/processors", CancellationToken)).ReadAsync<List<ProcessorResponse>>();

        processors.ShouldAllBe(processor => processor.Circuit == CircuitState.Closed);
    }

    private WebApplicationFactory<Program> WithBreaker(FakeTimeProvider time, int threshold, Action<IServiceCollection>? configure = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CircuitBreaker:Enabled", "true");
            builder.UseSetting("CircuitBreaker:FailureThreshold", threshold.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("CircuitBreaker:OpenDuration", OpenDuration.ToString());
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(time);
                configure?.Invoke(services);
            });
        });

    [Fact]
    public async Task A_trial_taken_by_a_request_that_loses_a_key_race_goes_to_the_next_payment()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var oneAnswers = AuthorizationOutcome.Approved;
        var hiddenKeys = new HashSet<string>();
        await using var api = WithBreaker(time, threshold: 1, services =>
        {
            services.UseOnlyProcessors(
                new ScriptedProcessor(TestProcessors.Profile("one", feeBasisPoints: 100), _ => Task.FromResult(new AuthorizationResult(oneAnswers))),
                new ScriptedProcessor(TestProcessors.Profile("two", feeBasisPoints: 200), _ => Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved))));
            HideIdempotencyKeys(services, hiddenKeys);
        });
        var client = await api.MerchantClientAsync();
        var key = Guid.NewGuid().ToString();
        (await SendPaymentAsync(client, key)).StatusCode.ShouldBe(HttpStatusCode.Created);
        oneAnswers = AuthorizationOutcome.Unavailable;
        await client.CreatePaymentAsync(); // One fails once: its circuit opens.
        oneAnswers = AuthorizationOutcome.Approved;
        time.Advance(OpenDuration);

        // The lookup misses the payment saved with the key, as when a concurrent request saves first:
        // this request takes one's trial, then loses the race when it saves.
        hiddenKeys.Add(key);
        await (await SendPaymentAsync(client, key)).ShouldBeProblemAsync(HttpStatusCode.Conflict, PaymentsController.KeyInUseCode);

        Describe(await client.CreatePaymentAsync()).ShouldBe(["1 one Approved"]);
    }

    [Fact]
    public async Task A_trial_taken_while_failing_over_goes_to_the_next_payment_when_a_retry_recovered_the_payment()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var twoAnswers = AuthorizationOutcome.Unavailable;
        string? recoveredKey = null;
        HttpClient? client = null;
        IServiceProvider? services = null;
        async Task<AuthorizationResult> OneAuthorizes(AuthorizationRequest request)
        {
            if (recoveredKey is not null)
            {
                // While one is called, a retry finds the key abandoned and recovers the payment.
                await using var scope = services!.CreateAsyncScope();
                var abandonedAt = time.GetUtcNow() - IdempotencyRecord.AbandonedAfter - TimeSpan.FromSeconds(1);
                await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<IdempotencyRecord>()
                    .Where(record => record.Key == recoveredKey)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(record => record.CreatedAt, abandonedAt), CancellationToken);
                var retry = await SendPaymentAsync(client!, recoveredKey);
                (await retry.ReadAsync<PaymentResponse>()).Status.ShouldBe(PaymentStatus.Unknown);
            }

            return new AuthorizationResult(AuthorizationOutcome.Unavailable);
        }

        await using var api = WithBreaker(time, threshold: 1, services => services.UseOnlyProcessors(
            new ScriptedProcessor(TestProcessors.Profile("one", feeBasisPoints: 100), OneAuthorizes),
            new ScriptedProcessor(TestProcessors.Profile("two", feeBasisPoints: 200), _ => Task.FromResult(new AuthorizationResult(twoAnswers)))));
        services = api.Services;
        client = await api.MerchantClientAsync();
        await client.CreatePaymentAsync(); // One and two fail once: both circuits open.
        twoAnswers = AuthorizationOutcome.Approved;
        time.Advance(OpenDuration);

        // One's trial fails, two's trial is taken for the failover, whose save then conflicts with the recovery.
        recoveredKey = Guid.NewGuid().ToString();
        (await SendPaymentAsync(client, recoveredKey)).StatusCode.ShouldBe(HttpStatusCode.Created);
        recoveredKey = null;

        Describe(await client.CreatePaymentAsync()).ShouldBe(["1 two Approved"]);
    }

    private static async Task<CircuitState> CircuitOf(HttpClient client, string processor) =>
        (await (await client.GetAsync("/api/v1/processors", CancellationToken)).ReadAsync<List<ProcessorResponse>>())
            .Single(response => response.Name == processor).Circuit;

    private static string[] Describe(PaymentResponse payment) =>
        [.. payment.Attempts.Select(attempt => $"{attempt.Number} {attempt.Processor} {attempt.Outcome}")];

    private static async Task<HttpResponseMessage> SendPaymentAsync(HttpClient client, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments")
        {
            Content = JsonContent.Create(new CreatePaymentRequest(1050, Currency.USD, "tok_approved"), options: PaymentApi.Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, key);
        return await client.SendAsync(request, CancellationToken);
    }

    // Lookups of these keys find nothing, as when a concurrent request has not saved its payment yet.
    private static void HideIdempotencyKeys(IServiceCollection services, HashSet<string> hidden)
    {
        var registration = services.Single(service => service.ServiceType == typeof(IIdempotencyRecordRepository));
        var implementation = registration.ImplementationType!;
        services.Remove(registration);
        services.AddScoped(implementation);
        services.AddScoped<IIdempotencyRecordRepository>(provider =>
            new KeyHidingRepository((IIdempotencyRecordRepository)provider.GetRequiredService(implementation), hidden));
    }

    private sealed class KeyHidingRepository(IIdempotencyRecordRepository inner, HashSet<string> hidden) : IIdempotencyRecordRepository
    {
        public void Add(IdempotencyRecord record) => inner.Add(record);

        public async Task<IdempotencyRecord?> FindAsync(Guid merchantId, string key, CancellationToken cancellationToken) =>
            hidden.Contains(key) ? null : await inner.FindAsync(merchantId, key, cancellationToken);

        public Task<IdempotencyRecord?> FindForUpdateAsync(Guid merchantId, string key, CancellationToken cancellationToken) =>
            inner.FindForUpdateAsync(merchantId, key, cancellationToken);
    }

    private sealed class ScriptedProcessor(ProcessorProfile profile, Func<AuthorizationRequest, Task<AuthorizationResult>> authorize) : IPaymentProcessor
    {
        public ProcessorProfile Profile => profile;

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) => authorize(request);

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
