namespace PaymentOrchestrator.Application.Metrics;

/// <summary>Counts a merchant's authorization attempts per processor: a read-only report (D-042).</summary>
public interface IProcessorMetricsReader
{
    /// <summary>The attempts of the merchant's payments created from <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive).</summary>
    Task<IReadOnlyList<ProcessorAttemptCounts>> ReadAsync(
        Guid merchantId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
}

/// <summary>One processor's attempts, counted by the database.</summary>
/// <param name="Pending">Attempts with no answer yet, or that never got one.</param>
/// <param name="Failovers">Attempts after another processor's: the processor took the payment over.</param>
/// <param name="Answered">Attempts with a duration, the ones the latency is about.</param>
/// <param name="AnsweredWithin">
/// Cumulative: how many answers took at most each of <see cref="ProcessorMetrics.LatencyBoundsMs"/>, in order.
/// </param>
public sealed record ProcessorAttemptCounts(
    string Processor,
    long Attempts,
    long Approved,
    long Declined,
    long Unavailable,
    long TimedOut,
    long Errors,
    long Pending,
    long Failovers,
    long Answered,
    long TotalDurationMs,
    long? MaxDurationMs,
    IReadOnlyList<long> AnsweredWithin);
