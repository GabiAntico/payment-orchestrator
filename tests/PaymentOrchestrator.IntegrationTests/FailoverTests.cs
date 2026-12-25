using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Api.Routing;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// Against the simulated processors: a USD payment's default route is alpha, charlie, bravo (cheapest first).
public class FailoverTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_unavailable_processor_fails_over_to_the_next_one_which_then_owns_the_payment()
    {
        var client = await factory.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync("tok_alpha_unavailable");

        payment.Status.ShouldBe(PaymentStatus.Authorized);
        payment.Processor.ShouldBe("charlie");
        Describe(payment).ShouldBe(["1 alpha Unavailable", "2 charlie Approved"]);
        payment.Attempts.ShouldAllBe(attempt => attempt.CompletedAt != null && attempt.DurationMs >= 0);
        (await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_timeout_never_fails_over_because_the_processor_may_have_charged()
    {
        var client = await factory.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync("tok_alpha_timeout");

        payment.Status.ShouldBe(PaymentStatus.Unknown);
        payment.StatusReason.ShouldBe(PaymentService.ProcessorTimeout);
        payment.Processor.ShouldBe("alpha");
        Describe(payment).ShouldBe(["1 alpha Timeout"]);
    }

    [Fact]
    public async Task A_decline_never_fails_over_because_it_is_the_issuer_s_answer()
    {
        var client = await factory.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync("tok_declined_card_blocked");

        payment.Status.ShouldBe(PaymentStatus.Declined);
        Describe(payment).ShouldBe(["1 alpha Declined"]);
        payment.Attempts[0].Reason.ShouldBe("card_blocked");
    }

    [Theory]
    [InlineData(Currency.USD, new[] { "1 alpha Unavailable", "2 charlie Unavailable", "3 bravo Unavailable" })]
    [InlineData(Currency.ARS, new[] { "1 alpha Unavailable", "2 bravo Unavailable" })]
    public async Task When_every_processor_of_the_route_is_unavailable_the_payment_fails(Currency currency, string[] attempts)
    {
        var client = await factory.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync("tok_processor_unavailable", currency);

        payment.Status.ShouldBe(PaymentStatus.Failed);
        payment.StatusReason.ShouldBe(PaymentService.NoProcessorAvailable);
        Describe(payment).ShouldBe(attempts);
    }

    [Fact]
    public async Task Failover_stays_within_the_route_of_the_merchant_s_rule()
    {
        var client = await factory.MerchantClientAsync();
        (await client.PutAsJsonAsync(
            "/api/v1/routing-rules",
            new ReplaceRoutingRulesRequest([new RoutingRuleDto(Currency.USD, null, null, ["bravo"])]),
            PaymentApi.Json,
            CancellationToken)).EnsureSuccessStatusCode();

        var payment = await client.CreatePaymentAsync("tok_bravo_unavailable");

        payment.Status.ShouldBe(PaymentStatus.Failed);
        Describe(payment).ShouldBe(["1 bravo Unavailable"]);
    }

    [Fact]
    public async Task Each_attempt_is_saved_before_its_processor_is_called()
    {
        var savedBeforeCalls = new List<bool>();
        IServiceProvider? services = null;
        async Task<AuthorizationResult> Inspect(AuthorizationRequest request, AuthorizationOutcome answer)
        {
            await using var scope = services!.CreateAsyncScope();
            savedBeforeCalls.Add(await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>()
                .Set<PaymentAttempt>().AnyAsync(attempt => attempt.Id == request.AttemptId && attempt.Outcome == null, CancellationToken));
            return new AuthorizationResult(answer);
        }

        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.UseOnlyProcessors(
                new InspectingProcessor(TestProcessors.Profile("first", feeBasisPoints: 100), request => Inspect(request, AuthorizationOutcome.Unavailable)),
                new InspectingProcessor(TestProcessors.Profile("second", feeBasisPoints: 200), request => Inspect(request, AuthorizationOutcome.Approved)))));
        services = api.Services;
        var client = await api.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync();

        Describe(payment).ShouldBe(["1 first Unavailable", "2 second Approved"]);
        savedBeforeCalls.ShouldBe([true, true]);
    }

    [Fact]
    public async Task No_new_attempt_starts_when_it_could_outlast_the_idempotency_key()
    {
        // Each processor takes 50 s to say it is unavailable. A third attempt would start at 100 s and
        // could end at 130 s, after the key counts as abandoned (120 s): it is not started.
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        Task<AuthorizationResult> SlowlyUnavailable(AuthorizationRequest request)
        {
            time.Advance(TimeSpan.FromSeconds(50));
            return Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Unavailable));
        }

        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(time);
            services.UseOnlyProcessors(
                new InspectingProcessor(TestProcessors.Profile("one", feeBasisPoints: 100), SlowlyUnavailable),
                new InspectingProcessor(TestProcessors.Profile("two", feeBasisPoints: 200), SlowlyUnavailable),
                new InspectingProcessor(TestProcessors.Profile("three", feeBasisPoints: 300), SlowlyUnavailable));
        }));
        var client = await api.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync();

        payment.Status.ShouldBe(PaymentStatus.Failed);
        Describe(payment).ShouldBe(["1 one Unavailable", "2 two Unavailable"]);
    }

    [Fact]
    public async Task Capture_names_the_authorization_by_the_attempt_the_processor_approved()
    {
        var references = new List<Guid>();
        var second = new InspectingProcessor(
            TestProcessors.Profile("second", feeBasisPoints: 200),
            request =>
            {
                references.Add(request.AttemptId);
                return Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));
            },
            capture: request => references.Add(request.AuthorizationId));
        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.UseOnlyProcessors(
                new InspectingProcessor(
                    TestProcessors.Profile("first", feeBasisPoints: 100),
                    _ => Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Unavailable))),
                second)));
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();

        (await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken)).EnsureSuccessStatusCode();

        references.Count.ShouldBe(2);
        references[1].ShouldBe(references[0]);
        references[0].ShouldNotBe(payment.Id);
    }

    private static string[] Describe(PaymentResponse payment) =>
        [.. payment.Attempts.Select(attempt => $"{attempt.Number} {attempt.Processor} {attempt.Outcome}")];

    private sealed class InspectingProcessor(
        ProcessorProfile profile,
        Func<AuthorizationRequest, Task<AuthorizationResult>> authorize,
        Action<PaymentOperationRequest>? capture = null) : IPaymentProcessor
    {
        public ProcessorProfile Profile => profile;

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            authorize(request);

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken)
        {
            capture?.Invoke(request);
            return Task.FromResult(true);
        }

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Pending));

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
