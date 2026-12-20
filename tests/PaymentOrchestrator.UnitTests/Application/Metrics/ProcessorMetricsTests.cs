using PaymentOrchestrator.Application.Metrics;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Metrics;

// From the database's counts to what the panel shows (D-042).
public class ProcessorMetricsTests
{
    [Fact]
    public void The_approval_rate_counts_only_the_issuers_answers_and_the_failure_rate_only_the_processors()
    {
        var metrics = ProcessorMetrics.From(Counts(approved: 6, declined: 2, unavailable: 1, timedOut: 1, errors: 0, pending: 2));

        metrics.Attempts.ShouldBe(12);
        metrics.ApprovalRate.ShouldBe(0.75m);    // 6 of 8.
        metrics.FailureRate.ShouldBe(0.2m);      // 2 of the 10 that got an outcome; the 2 pending are not failures yet.
    }

    [Fact]
    public void Rates_are_rounded_to_four_places()
    {
        ProcessorMetrics.From(Counts(approved: 2, declined: 1)).ApprovalRate.ShouldBe(0.6667m);
    }

    [Fact]
    public void Without_answers_there_are_no_rates_or_latency()
    {
        var metrics = ProcessorMetrics.From(Counts(pending: 3));

        (metrics.ApprovalRate, metrics.FailureRate, metrics.AverageLatencyMs, metrics.P95LatencyMs).ShouldBe((null, null, null, null));
        metrics.Latency.Sum(bucket => bucket.Count).ShouldBe(0);
    }

    [Fact]
    public void Only_issuer_declines_make_a_zero_approval_rate_not_a_missing_one()
    {
        ProcessorMetrics.From(Counts(declined: 4)).ApprovalRate.ShouldBe(0m);
        ProcessorMetrics.From(Counts(unavailable: 4)).ApprovalRate.ShouldBeNull();
    }

    [Theory]
    [InlineData(new long[] { 95, 100, 100, 100, 100, 100 }, 100)]   // Exactly 95 of 100 within the first bound.
    [InlineData(new long[] { 94, 95, 100, 100, 100, 100 }, 250)]    // One short: the next bound.
    [InlineData(new long[] { 0, 0, 0, 0, 0, 95 }, 5000)]
    [InlineData(new long[] { 0, 0, 0, 0, 0, 94 }, 7300)]            // Past the last bound: the slowest answer.
    public void The_p95_is_the_first_bound_that_holds_95_percent_of_100_answers(long[] within, long expected)
    {
        var metrics = ProcessorMetrics.From(Counts(approved: 100, answered: 100, within: within, maxMs: 7300));

        metrics.P95LatencyMs.ShouldBe(expected);
    }

    [Fact]
    public void With_one_answer_the_p95_is_its_range()
    {
        ProcessorMetrics.From(Counts(approved: 1, answered: 1, within: [0, 0, 1, 1, 1, 1], maxMs: 300)).P95LatencyMs.ShouldBe(500);
    }

    [Fact]
    public void The_cumulative_counts_become_one_count_per_range_and_the_average_is_rounded()
    {
        var metrics = ProcessorMetrics.From(Counts(approved: 3, answered: 3, totalMs: 1001, within: [1, 1, 2, 2, 2, 2], maxMs: 9000));

        metrics.AverageLatencyMs.ShouldBe(334); // 333.67.
        metrics.Latency.Select(bucket => (bucket.OverMs, bucket.UpToMs, bucket.Count)).ShouldBe(
        [
            (0L, (long?)100L, 1L), (100L, 250L, 0L), (250L, 500L, 1L), (500L, 1000L, 0L), (1000L, 2500L, 0L), (2500L, 5000L, 0L), (5000L, null, 1L),
        ]);
    }

    [Fact]
    public void A_processor_with_no_attempts_has_zeros()
    {
        var metrics = ProcessorMetrics.None("bravo");

        (metrics.Processor, metrics.Attempts, metrics.ApprovalRate).ShouldBe(("bravo", 0L, null));
        metrics.Latency.Count.ShouldBe(ProcessorMetrics.LatencyBoundsMs.Count + 1);
    }

    [Fact]
    public void Counts_need_one_cumulative_count_per_bound()
    {
        Should.Throw<ArgumentException>(() => ProcessorMetrics.From(Counts(within: [1, 2])));
    }

    private static ProcessorAttemptCounts Counts(
        long approved = 0, long declined = 0, long unavailable = 0, long timedOut = 0, long errors = 0, long pending = 0,
        long answered = 0, long totalMs = 0, long[]? within = null, long? maxMs = null) =>
        new(
            "alpha",
            approved + declined + unavailable + timedOut + errors + pending,
            approved,
            declined,
            unavailable,
            timedOut,
            errors,
            pending,
            Failovers: 0,
            answered,
            totalMs,
            maxMs,
            within ?? [0, 0, 0, 0, 0, 0]);
}
