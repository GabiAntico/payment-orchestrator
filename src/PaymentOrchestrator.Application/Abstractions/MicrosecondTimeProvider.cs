namespace PaymentOrchestrator.Application.Abstractions;

/// <summary>
/// The system clock, cut to the microsecond: the finest time both databases keep (SQL Server keeps 100
/// nanoseconds, PostgreSQL one microsecond). A time read back from the database is then the same one the API
/// answered with when it was saved (D-045).
/// </summary>
public sealed class MicrosecondTimeProvider : TimeProvider
{
    public static MicrosecondTimeProvider Instance { get; } = new();

    private MicrosecondTimeProvider()
    {
    }

    public override DateTimeOffset GetUtcNow() => Truncate(base.GetUtcNow());

    /// <summary>The time without what is finer than a microsecond.</summary>
    public static DateTimeOffset Truncate(DateTimeOffset time) => time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMicrosecond));
}
