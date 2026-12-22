using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Overview;

/// <summary>Totals of a merchant's payments and discrepancies, counted by the database (D-048).</summary>
public interface IMerchantOverviewReader
{
    /// <summary>
    /// The merchant's payments created from <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive),
    /// grouped by status and currency.
    /// </summary>
    Task<IReadOnlyList<PaymentTotals>> ReadPaymentsAsync(
        Guid merchantId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    /// <summary>The merchant's discrepancies on the settlement days <paramref name="from"/> to <paramref name="to"/>, both included.</summary>
    Task<long> CountDiscrepanciesAsync(Guid merchantId, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>A merchant's payments of one status and currency.</summary>
/// <param name="Amount">Their amounts added up, in minor units.</param>
/// <param name="Refunded">What was refunded of them, in minor units.</param>
public sealed record PaymentTotals(PaymentStatus Status, Currency Currency, long Count, long Amount, long Refunded);
