using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Overview;

/// <summary>A merchant's activity over some UTC days, both included: what the panel's home page shows (D-048).</summary>
/// <param name="Payments">The payments created in the period.</param>
/// <param name="Statuses">How many of them are in each status now: every status, in lifecycle order.</param>
/// <param name="ApprovalRate">
/// Approved ÷ (approved + declined), by payment: how often the issuer said yes, failovers included. Payments with no
/// answer (pending, failed, unknown) are left out. Null with none.
/// </param>
/// <param name="Volumes">The money of those payments, one entry per currency they use, by currency code.</param>
/// <param name="Discrepancies">What reconciliation found on the settlement days of the period.</param>
public sealed record MerchantOverview(
    DateOnly From,
    DateOnly To,
    long Payments,
    IReadOnlyList<StatusCount> Statuses,
    decimal? ApprovalRate,
    IReadOnlyList<CurrencyVolume> Volumes,
    long Discrepancies)
{
    // Every status an issuer's approval leads to, whatever happened next.
    private static readonly HashSet<PaymentStatus> Approved =
    [
        PaymentStatus.Authorized, PaymentStatus.Captured, PaymentStatus.Voided, PaymentStatus.Expired,
        PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded,
    ];

    private static readonly HashSet<PaymentStatus> Captured =
        [PaymentStatus.Captured, PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded];

    public static MerchantOverview Create(DateOnly from, DateOnly to, IReadOnlyList<PaymentTotals> totals, long discrepancies)
    {
        ArgumentNullException.ThrowIfNull(totals);

        var approved = totals.Where(total => Approved.Contains(total.Status)).Sum(total => total.Count);
        var declined = totals.Where(total => total.Status == PaymentStatus.Declined).Sum(total => total.Count);

        return new MerchantOverview(
            from,
            to,
            totals.Sum(total => total.Count),
            [.. Enum.GetValues<PaymentStatus>().Select(status =>
                new StatusCount(status, totals.Where(total => total.Status == status).Sum(total => total.Count)))],
            approved + declined == 0 ? null : Math.Round((decimal)approved / (approved + declined), 4, MidpointRounding.AwayFromZero),
            [.. totals
                .GroupBy(total => total.Currency)
                .OrderBy(group => group.Key.ToString(), StringComparer.Ordinal)
                .Select(group => new CurrencyVolume(
                    group.Key,
                    group.Where(total => total.Status == PaymentStatus.Authorized).Sum(total => total.Amount),
                    group.Where(total => Captured.Contains(total.Status)).Sum(total => total.Amount),
                    group.Sum(total => total.Refunded)))],
            discrepancies);
    }
}

public sealed record StatusCount(PaymentStatus Status, long Count);

/// <summary>A currency's money, in minor units.</summary>
/// <param name="Held">Authorized and not captured yet: it expires if nobody captures it in time.</param>
/// <param name="Captured">Captured, before refunds.</param>
/// <param name="Refunded">Given back to the customers.</param>
public sealed record CurrencyVolume(Currency Currency, long Held, long Captured, long Refunded);
