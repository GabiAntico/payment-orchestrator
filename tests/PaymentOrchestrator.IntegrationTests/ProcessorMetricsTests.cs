using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Processors;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The metrics count payments by their day of creation, so the tests set the clock: 2038, a year no other test
// class uses (D-042).
public class ProcessorMetricsTests(ApiFactory factory)
{
    private const string Path = "/api/v1/processors/metrics";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_processor_counts_the_merchants_attempts_by_outcome_on_the_days_asked()
    {
        var (api, time) = WithClock(new DateTimeOffset(2038, 3, 10, 12, 0, 0, TimeSpan.Zero));
        await using var _ = api;
        var merchant = await api.MerchantClientAsync();
        await merchant.CreatePaymentAsync();                                              // alpha approves.
        await merchant.CreatePaymentAsync(SimulatedProcessor.DeclinedInsufficientFunds);  // alpha: the issuer says no.
        await merchant.CreatePaymentAsync("tok_alpha_unavailable");                       // alpha is down: charlie takes it.
        await merchant.CreatePaymentAsync(SimulatedProcessor.Timeout);                    // alpha does not answer in time.
        await (await api.MerchantClientAsync()).CreatePaymentAsync();                     // Another merchant's.
        time.Advance(TimeSpan.FromDays(1));
        await merchant.CreatePaymentAsync();                                              // The next day.

        var report = await MetricsAsync(merchant, "?from=2038-03-10&to=2038-03-10");

        report.From.ShouldBe(new DateOnly(2038, 3, 10));
        report.To.ShouldBe(new DateOnly(2038, 3, 10));
        report.Processors.Select(processor => processor.Processor).ShouldBe(["alpha", "bravo", "charlie"]);
        var alpha = report.Processors[0];
        (alpha.Attempts, alpha.Approved, alpha.Declined, alpha.Unavailable, alpha.TimedOut, alpha.Errors, alpha.Pending, alpha.Failovers)
            .ShouldBe((4L, 1L, 1L, 1L, 1L, 0L, 0L, 0L));
        alpha.ApprovalRate.ShouldBe(0.5m);  // 1 approved of 2 issuer answers: outages are not the issuer's.
        alpha.FailureRate.ShouldBe(0.5m);   // Down once and silent once, of 4.
        var bravo = report.Processors[1];
        (bravo.Attempts, bravo.ApprovalRate, bravo.FailureRate, bravo.AverageLatencyMs, bravo.P95LatencyMs).ShouldBe((0L, null, null, null, null));
        var charlie = report.Processors[2];
        (charlie.Attempts, charlie.Approved, charlie.Failovers, charlie.ApprovalRate, charlie.FailureRate).ShouldBe((1L, 1L, 1L, 1m, 0m));

        (await MetricsAsync(merchant, "?from=2038-03-10&to=2038-03-11")).Processors[0].Attempts.ShouldBe(5);
        (await MetricsAsync(merchant, "?from=2038-03-11&to=2038-03-11")).Processors[0].Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task Latency_is_counted_in_ranges_and_the_p95_is_the_range_that_holds_95_percent()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2038, 4, 10, 12, 0, 0, TimeSpan.Zero));
        // 18 quick answers, one of 300 ms and one of 6 s: 19 of 20 (95 %) took at most 500 ms.
        var processor = new SlowProcessor(time, [.. Enumerable.Repeat(80, 18), 300, 6000]);
        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(time);
            services.UseOnlyProcessors(processor);
        }));
        var merchant = await api.MerchantClientAsync();
        for (var i = 0; i < 20; i++)
        {
            await merchant.CreatePaymentAsync();
        }

        var alpha = (await MetricsAsync(merchant, "?from=2038-04-10&to=2038-04-10")).Processors.ShouldHaveSingleItem();

        alpha.Attempts.ShouldBe(20);
        alpha.AverageLatencyMs.ShouldBe(387); // (18 × 80 + 300 + 6,000) ÷ 20.
        alpha.P95LatencyMs.ShouldBe(500);
        alpha.Latency.Select(bucket => $"{bucket.OverMs}-{bucket.UpToMs}:{bucket.Count}").ShouldBe(
            ["0-100:18", "100-250:0", "250-500:1", "500-1000:0", "1000-2500:0", "2500-5000:0", "5000-:1"]);
    }

    [Fact]
    public async Task By_default_the_report_covers_the_last_seven_days_today_included()
    {
        var (api, time) = WithClock(new DateTimeOffset(2038, 5, 3, 23, 59, 0, TimeSpan.Zero));
        await using var _ = api;
        var merchant = await api.MerchantClientAsync();
        await merchant.CreatePaymentAsync();         // 2038-05-03: seven days before the 10th, so left out.
        time.Advance(TimeSpan.FromMinutes(2));
        await merchant.CreatePaymentAsync();         // 2038-05-04: the first of the seven days.
        time.Advance(TimeSpan.FromDays(6));          // 2038-05-10.

        var report = await MetricsAsync(merchant, string.Empty);

        (report.From, report.To).ShouldBe((new DateOnly(2038, 5, 4), new DateOnly(2038, 5, 10)));
        report.Processors.Single(processor => processor.Processor == "alpha").Attempts.ShouldBe(1);
    }

    [Theory]
    [InlineData("?from=2038-03-11&to=2038-03-10", HttpStatusCode.BadRequest)]
    [InlineData("?from=2038-01-01&to=2038-04-03", HttpStatusCode.BadRequest)]  // 93 days.
    [InlineData("?from=2038-01-01&to=2038-04-02", HttpStatusCode.OK)]          // 92 days, both ends included.
    [InlineData("?from=9999-12-30&to=9999-12-31", HttpStatusCode.OK)]
    [InlineData("?to=0001-01-02", HttpStatusCode.OK)]
    [InlineData("?from=yesterday", HttpStatusCode.BadRequest)]
    public async Task The_period_is_one_to_92_days(string query, HttpStatusCode expected)
    {
        var merchant = await factory.MerchantClientAsync();

        (await merchant.GetAsync(Path + query, CancellationToken)).StatusCode.ShouldBe(expected);
    }

    [Fact]
    public async Task Only_a_merchant_sees_metrics()
    {
        (await factory.CreateClient().GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<ProcessorMetricsResponse> MetricsAsync(HttpClient merchant, string query)
    {
        var response = await merchant.GetAsync(Path + query, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadAsync<ProcessorMetricsResponse>();
    }

    private (WebApplicationFactory<Program> Api, FakeTimeProvider Time) WithClock(DateTimeOffset now)
    {
        var time = new FakeTimeProvider(now);
        return (factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time))), time);
    }

    // Approves every payment, each after the next of these delays on the test clock.
    private sealed class SlowProcessor(FakeTimeProvider time, int[] delaysMs) : IPaymentProcessor
    {
        private int calls;

        public ProcessorProfile Profile { get; } = TestProcessors.Profile(TestProcessors.DefaultProcessor);

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref calls) - 1;
            time.Advance(TimeSpan.FromMilliseconds(delaysMs[call % delaysMs.Length]));
            return Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));
        }

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Approved));
    }
}
