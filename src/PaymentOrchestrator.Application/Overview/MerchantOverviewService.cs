namespace PaymentOrchestrator.Application.Overview;

/// <summary>A merchant's activity at a glance, for the panel's home page (D-048).</summary>
public sealed class MerchantOverviewService(IMerchantOverviewReader reader)
{
    /// <summary>The longest period an overview covers, as the processor metrics (D-042).</summary>
    public const int MaxDays = 92;

    /// <summary>The payments the merchant created on these UTC days and the discrepancies of those settlement days.</summary>
    public async Task<MerchantOverview> GetAsync(Guid merchantId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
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

        var payments = await reader.ReadPaymentsAsync(merchantId, start, end, cancellationToken);
        var discrepancies = await reader.CountDiscrepanciesAsync(merchantId, from, to, cancellationToken);

        return MerchantOverview.Create(from, to, payments, discrepancies);
    }
}
