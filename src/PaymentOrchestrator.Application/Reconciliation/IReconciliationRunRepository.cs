using PaymentOrchestrator.Domain.Reconciliation;

namespace PaymentOrchestrator.Application.Reconciliation;

public interface IReconciliationRunRepository
{
    void Add(ReconciliationRun run);

    /// <summary>The processors and days already reconciled, from <paramref name="from"/> to <paramref name="to"/> inclusive.</summary>
    Task<IReadOnlyCollection<DueReconciliation>> CompletedAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>A processor's day to reconcile: where a page of the reconciliation job ends, and the next one starts.</summary>
public sealed record DueReconciliation(string Processor, DateOnly Day);
