namespace PaymentOrchestrator.Domain.Reconciliation;

/// <summary>
/// The reconciliation of one processor's settlement file for one day (D-034): how many lines it had, how
/// many matched the orchestrator's records exactly, and every difference found. Made once per processor
/// and day.
/// </summary>
public sealed class ReconciliationRun
{
    private readonly List<Discrepancy> discrepancies = [];

    // For EF Core, which creates the object and then sets its properties.
    private ReconciliationRun() => Processor = string.Empty;

    private ReconciliationRun(string processor, DateOnly day, int settlementLines, int matched, IEnumerable<Discrepancy> found, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7(now);
        Processor = processor;
        Day = day;
        SettlementLines = settlementLines;
        Matched = matched;
        discrepancies.AddRange(found);
        CompletedAt = now;
    }

    public Guid Id { get; private set; }

    public string Processor { get; private set; }

    /// <summary>The settlement day, in UTC.</summary>
    public DateOnly Day { get; private set; }

    public int SettlementLines { get; private set; }

    /// <summary>Lines of the file that matched one of the orchestrator's records with no difference.</summary>
    public int Matched { get; private set; }

    public IReadOnlyList<Discrepancy> Discrepancies => discrepancies;

    public DateTimeOffset CompletedAt { get; private set; }

    public static ReconciliationRun Complete(
        string processor, DateOnly day, int settlementLines, int matched, IEnumerable<Discrepancy> discrepancies, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processor);
        ArgumentOutOfRangeException.ThrowIfNegative(settlementLines);
        ArgumentOutOfRangeException.ThrowIfNegative(matched);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(matched, settlementLines);
        ArgumentNullException.ThrowIfNull(discrepancies);
        return new(processor, day, settlementLines, matched, discrepancies, now);
    }
}
