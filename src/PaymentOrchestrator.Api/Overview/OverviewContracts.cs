using PaymentOrchestrator.Application.Overview;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Api.Overview;

/// <param name="From">The first UTC day, included.</param>
/// <param name="To">The last UTC day, included.</param>
/// <param name="Payments">The payments created in the period.</param>
/// <param name="Statuses">How many of them are in each status now: every status, zeros included, in lifecycle order.</param>
/// <param name="ApprovalRate">
/// Approved ÷ (approved + declined) payments, from 0 to 1: how often the issuers said yes. Payments still pending,
/// failed or unknown are left out. Null with none.
/// </param>
/// <param name="Volumes">Their money, one entry per currency they use.</param>
/// <param name="Discrepancies">What reconciliation found on the settlement days of the period.</param>
public sealed record OverviewResponse(
    DateOnly From,
    DateOnly To,
    long Payments,
    IReadOnlyList<StatusCountResponse> Statuses,
    decimal? ApprovalRate,
    IReadOnlyList<CurrencyVolumeResponse> Volumes,
    long Discrepancies)
{
    // Named For, not From: the overview already has a From, its first day.
    public static OverviewResponse For(MerchantOverview overview)
    {
        ArgumentNullException.ThrowIfNull(overview);
        return new(
            overview.From,
            overview.To,
            overview.Payments,
            [.. overview.Statuses.Select(status => new StatusCountResponse(status.Status, status.Count))],
            overview.ApprovalRate,
            [.. overview.Volumes.Select(volume => new CurrencyVolumeResponse(volume.Currency, volume.Held, volume.Captured, volume.Refunded))],
            overview.Discrepancies);
    }
}

public sealed record StatusCountResponse(PaymentStatus Status, long Count);

/// <summary>A currency's money, in minor units: 1050 is 10.50.</summary>
/// <param name="Held">Authorized and not captured yet: it expires if nobody captures it within 7 days.</param>
/// <param name="Captured">Captured, before refunds.</param>
/// <param name="Refunded">Given back to the customers.</param>
public sealed record CurrencyVolumeResponse(Currency Currency, long Held, long Captured, long Refunded);
