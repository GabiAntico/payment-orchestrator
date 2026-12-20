namespace PaymentOrchestrator.Application.Metrics;

/// <summary>How a processor did with a merchant's payments over some days (D-042).</summary>
/// <param name="ApprovalRate">
/// Approved ÷ (approved + declined): how often the issuer said yes. Outages are left out, because they are not the
/// issuer's answer. Null with no such answers.
/// </param>
/// <param name="FailureRate">
/// (Unavailable + timed out + errors) ÷ answered attempts: how often the processor itself failed. Null with none.
/// </param>
/// <param name="AverageLatencyMs">The mean time to answer. Null with no answers.</param>
/// <param name="P95LatencyMs">
/// At most this long for 95 % of answers: the first histogram bound that holds them, or the slowest answer when
/// they go past the last bound. An upper bound, as with any histogram. Null with no answers.
/// </param>
/// <param name="Latency">How many answers fell in each range; the last one has no upper bound.</param>
public sealed record ProcessorMetrics(
    string Processor,
    long Attempts,
    long Approved,
    long Declined,
    long Unavailable,
    long TimedOut,
    long Errors,
    long Pending,
    long Failovers,
    decimal? ApprovalRate,
    decimal? FailureRate,
    long? AverageLatencyMs,
    long? P95LatencyMs,
    IReadOnlyList<LatencyBucket> Latency)
{
    /// <summary>The histogram's upper bounds, in milliseconds, as a monitoring system would set them.</summary>
    public static IReadOnlyList<int> LatencyBoundsMs { get; } = [100, 250, 500, 1000, 2500, 5000];

    public static ProcessorMetrics From(ProcessorAttemptCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        if (counts.AnsweredWithin.Count != LatencyBoundsMs.Count)
        {
            throw new ArgumentException("One cumulative count per latency bound.", nameof(counts));
        }

        var issuerAnswers = counts.Approved + counts.Declined;
        var processorFailures = counts.Unavailable + counts.TimedOut + counts.Errors;
        var outcomes = counts.Attempts - counts.Pending;

        return new ProcessorMetrics(
            counts.Processor,
            counts.Attempts,
            counts.Approved,
            counts.Declined,
            counts.Unavailable,
            counts.TimedOut,
            counts.Errors,
            counts.Pending,
            counts.Failovers,
            Rate(counts.Approved, issuerAnswers),
            Rate(processorFailures, outcomes),
            counts.Answered == 0 ? null : (long)Math.Round((decimal)counts.TotalDurationMs / counts.Answered, MidpointRounding.AwayFromZero),
            P95(counts),
            Buckets(counts));
    }

    /// <summary>The same processor with no attempts in the period, so every processor shows up.</summary>
    public static ProcessorMetrics None(string processor) =>
        From(new ProcessorAttemptCounts(processor, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, [.. LatencyBoundsMs.Select(_ => 0L)]));

    private static decimal? Rate(long part, long whole) =>
        whole == 0 ? null : Math.Round((decimal)part / whole, 4, MidpointRounding.AwayFromZero);

    private static long? P95(ProcessorAttemptCounts counts)
    {
        if (counts.Answered == 0)
        {
            return null;
        }

        // The smallest number of answers that is 95 % of them, counted in whole answers: 95 of 100, 19 of 20, 1 of 1.
        var needed = (counts.Answered * 95 + 99) / 100;
        for (var i = 0; i < LatencyBoundsMs.Count; i++)
        {
            if (counts.AnsweredWithin[i] >= needed)
            {
                return LatencyBoundsMs[i];
            }
        }

        return counts.MaxDurationMs;
    }

    private static List<LatencyBucket> Buckets(ProcessorAttemptCounts counts)
    {
        var buckets = new List<LatencyBucket>(LatencyBoundsMs.Count + 1);
        var below = 0L;
        for (var i = 0; i < LatencyBoundsMs.Count; i++)
        {
            buckets.Add(new LatencyBucket(i == 0 ? 0 : LatencyBoundsMs[i - 1], LatencyBoundsMs[i], counts.AnsweredWithin[i] - below));
            below = counts.AnsweredWithin[i];
        }

        buckets.Add(new LatencyBucket(LatencyBoundsMs[^1], null, counts.Answered - below));
        return buckets;
    }
}

/// <summary>Answers that took more than <paramref name="OverMs"/> and at most <paramref name="UpToMs"/> (no limit when null).</summary>
public sealed record LatencyBucket(long OverMs, long? UpToMs, long Count);

/// <summary>A merchant's processors over some UTC days, both included.</summary>
public sealed record ProcessorMetricsReport(DateOnly From, DateOnly To, IReadOnlyList<ProcessorMetrics> Processors);
