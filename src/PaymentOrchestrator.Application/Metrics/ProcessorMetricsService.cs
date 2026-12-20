using PaymentOrchestrator.Application.Payments;

namespace PaymentOrchestrator.Application.Metrics;

/// <summary>The processor metrics a merchant sees in the panel (D-042).</summary>
public sealed class ProcessorMetricsService(IProcessorMetricsReader reader, ProcessorRouter processors)
{
    /// <summary>The longest period a report covers: the counts stay one quick query.</summary>
    public const int MaxDays = 92;

    /// <summary>
    /// Every processor, those without attempts included, over the payments the merchant created on these UTC days
    /// (both included), by name.
    /// </summary>
    public async Task<ProcessorMetricsReport> GetAsync(Guid merchantId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (to < from || to.DayNumber - from.DayNumber >= MaxDays)
        {
            throw new ArgumentOutOfRangeException(nameof(to), $"From 1 to {MaxDays} days, and from not after to.");
        }

        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        // The day after the last one; there is none after 9999-12-31.
        var end = to == DateOnly.MaxValue
            ? DateTimeOffset.MaxValue
            : new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var counted = await reader.ReadAsync(merchantId, start, end, cancellationToken);

        // A processor that is no longer configured still shows up if it had attempts in the period.
        var metrics = counted.ToDictionary(counts => counts.Processor, ProcessorMetrics.From, StringComparer.Ordinal);
        foreach (var profile in processors.Profiles)
        {
            metrics.TryAdd(profile.Name, ProcessorMetrics.None(profile.Name));
        }

        return new ProcessorMetricsReport(from, to, [.. metrics.Values.OrderBy(processor => processor.Processor, StringComparer.Ordinal)]);
    }
}
