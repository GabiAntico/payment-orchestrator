using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Api.Processors;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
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

    private WebApplicationFactory<Program> WithBreaker(FakeTimeProvider time, int threshold) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CircuitBreaker:Enabled", "true");
            builder.UseSetting("CircuitBreaker:FailureThreshold", threshold.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("CircuitBreaker:OpenDuration", OpenDuration.ToString());
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time));
        });

    private static async Task<CircuitState> CircuitOf(HttpClient client, string processor) =>
        (await (await client.GetAsync("/api/v1/processors", CancellationToken)).ReadAsync<List<ProcessorResponse>>())
            .Single(response => response.Name == processor).Circuit;

    private static string[] Describe(PaymentResponse payment) =>
        [.. payment.Attempts.Select(attempt => $"{attempt.Number} {attempt.Processor} {attempt.Outcome}")];
}
