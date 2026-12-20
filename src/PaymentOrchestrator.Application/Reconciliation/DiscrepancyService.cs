namespace PaymentOrchestrator.Application.Reconciliation;

/// <summary>
/// What reconciliation found about a merchant's payments (D-036). Each merchant sees only its own
/// discrepancies; one about an authorization the orchestrator has no payment for belongs to no merchant.
/// </summary>
public sealed class DiscrepancyService(IReconciliationRunRepository runs)
{
    public Task<IReadOnlyList<MerchantDiscrepancy>> ListAsync(
        Guid merchantId, DiscrepancyFilter filter, Guid? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        return runs.ListForMerchantAsync(merchantId, filter, after, limit, cancellationToken);
    }

    public Task<MerchantDiscrepancy?> FindAsync(Guid merchantId, Guid discrepancyId, CancellationToken cancellationToken) =>
        runs.FindForMerchantAsync(merchantId, discrepancyId, cancellationToken);
}
