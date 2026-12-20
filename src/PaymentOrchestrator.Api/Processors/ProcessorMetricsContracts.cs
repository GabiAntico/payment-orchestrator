using PaymentOrchestrator.Application.Metrics;

namespace PaymentOrchestrator.Api.Processors;

/// <param name="From">The first UTC day, included.</param>
/// <param name="To">The last UTC day, included.</param>
/// <param name="Processors">Every processor, by name; those without attempts in the period have zeros.</param>
public sealed record ProcessorMetricsResponse(DateOnly From, DateOnly To, IReadOnlyList<ProcessorMetricsItem> Processors)
{
    // Named For, not From: the report already has a From, its first day.
    public static ProcessorMetricsResponse For(ProcessorMetricsReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new(report.From, report.To, [.. report.Processors.Select(ProcessorMetricsItem.From)]);
    }
}

/// <summary>How a processor did with the merchant's payments created in the period (D-042).</summary>
/// <param name="Attempts">Authorization attempts sent to it.</param>
/// <param name="Unavailable">Refused before processing (nothing charged); the payment failed over.</param>
/// <param name="TimedOut">No answer in time.</param>
/// <param name="Errors">A failure after the request was sent.</param>
/// <param name="Pending">No answer yet, or none ever came.</param>
/// <param name="Failovers">Attempts it took over from another processor.</param>
/// <param name="ApprovalRate">Approved ÷ (approved + declined), from 0 to 1: the issuers' answers. Null with none.</param>
/// <param name="FailureRate">(Unavailable + timed out + errors) ÷ answered attempts, from 0 to 1. Null with none.</param>
/// <param name="AverageLatencyMs">The mean time to answer, in milliseconds. Null with no answers.</param>
/// <param name="P95LatencyMs">95 % of answers took at most this long: a histogram bound, so an upper bound. Null with no answers.</param>
/// <param name="Latency">The answers per time range, in milliseconds.</param>
public sealed record ProcessorMetricsItem(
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
    IReadOnlyList<LatencyBucketResponse> Latency)
{
    public static ProcessorMetricsItem From(ProcessorMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        return new(
            metrics.Processor,
            metrics.Attempts,
            metrics.Approved,
            metrics.Declined,
            metrics.Unavailable,
            metrics.TimedOut,
            metrics.Errors,
            metrics.Pending,
            metrics.Failovers,
            metrics.ApprovalRate,
            metrics.FailureRate,
            metrics.AverageLatencyMs,
            metrics.P95LatencyMs,
            [.. metrics.Latency.Select(bucket => new LatencyBucketResponse(bucket.OverMs, bucket.UpToMs, bucket.Count))]);
    }
}

/// <param name="OverMs">Answers that took more than this…</param>
/// <param name="UpToMs">…and at most this; null for no limit.</param>
public sealed record LatencyBucketResponse(long OverMs, long? UpToMs, long Count);
