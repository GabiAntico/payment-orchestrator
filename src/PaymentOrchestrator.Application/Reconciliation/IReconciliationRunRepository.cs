using PaymentOrchestrator.Domain.Reconciliation;

namespace PaymentOrchestrator.Application.Reconciliation;

public interface IReconciliationRunRepository
{
    void Add(ReconciliationRun run);

    /// <summary>The processors and days already reconciled, from <paramref name="from"/> to <paramref name="to"/> inclusive.</summary>
    Task<IReadOnlyCollection<DueReconciliation>> CompletedAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>
    /// A page of the merchant's discrepancies that match the filter, newest day first: at most
    /// <paramref name="limit"/>, after the discrepancy <paramref name="after"/> when given.
    /// </summary>
    Task<IReadOnlyList<MerchantDiscrepancy>> ListForMerchantAsync(
        Guid merchantId, DiscrepancyFilter filter, Guid? after, int limit, CancellationToken cancellationToken);

    /// <summary>One of the merchant's discrepancies; null when there is none with that id, or it is another merchant's.</summary>
    Task<MerchantDiscrepancy?> FindForMerchantAsync(Guid merchantId, Guid discrepancyId, CancellationToken cancellationToken);
}

/// <summary>A processor's day to reconcile: where a page of the reconciliation job ends, and the next one starts.</summary>
public sealed record DueReconciliation(string Processor, DateOnly Day);

/// <summary>Which discrepancies to list; every filter given must match.</summary>
/// <param name="From">The first settlement day, inclusive.</param>
/// <param name="To">The last settlement day, inclusive.</param>
public sealed record DiscrepancyFilter(DiscrepancyKind? Kind = null, string? Processor = null, DateOnly? From = null, DateOnly? To = null);

/// <summary>A discrepancy with the run that found it: which processor's file, of which day, and when.</summary>
public sealed record MerchantDiscrepancy(Discrepancy Discrepancy, string Processor, DateOnly Day, DateTimeOffset ReconciledAt);
