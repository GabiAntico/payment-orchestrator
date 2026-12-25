using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Reconciliation;

namespace PaymentOrchestrator.Application.Reconciliation;

/// <summary>
/// Compares a processor's settlement file for a day with the orchestrator's records (D-034). Pure: it reads
/// nothing and saves nothing.
/// </summary>
/// <remarks>
/// <para>
/// A line of the day's file is matched with a record of the window (the day and its margins): the
/// orchestrator saves an operation after the processor did it, sometimes after midnight. A record of the
/// day itself is matched with a line of the day's file or of the end of the previous day's: the processor
/// did it a moment before, sometimes before midnight.
/// </para>
/// <para>
/// Captures match by authorization: there is at most one per authorization. Refunds have no shared id, so
/// they match by authorization and amount; a refund left on each side of one authorization is an amount
/// mismatch.
/// </para>
/// </remarks>
public static class Reconciler
{
    public static ReconciliationResult Compare(
        ProcessorProfile profile,
        ReconciliationWindow window,
        IReadOnlyList<SettlementLine> dayLines,
        IReadOnlyList<SettlementLine> previousDayLines,
        IReadOnlyList<RecordedOperation> captures,
        IReadOnlyList<RecordedOperation> refunds)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(window);
        var earlier = previousDayLines.Where(line => line.SettledAt >= window.From).ToList();
        var found = new List<Found>();
        var matched = 0;

        // Captures.
        var capturesByAuthorization = captures.ToDictionary(capture => capture.AuthorizationId);
        foreach (var line in dayLines.Where(line => line.Type == SettlementLineType.Capture))
        {
            if (!capturesByAuthorization.TryGetValue(line.AuthorizationId, out var ours))
            {
                found.Add(new(DiscrepancyKind.MissingInOurRecords, ReconciledOperation.Capture, line, null));
                continue;
            }

            // Without the processor's rate there is nothing to compare its fee with (D-055): only the amount counts.
            var expectedFee = profile.IsFeeKnown && profile.Supports(line.Currency) ? profile.Fee(Amount(line)).Amount : (long?)null;
            if (Amount(line) != ours.Amount)
            {
                found.Add(new(DiscrepancyKind.AmountMismatch, ReconciledOperation.Capture, line, ours));
            }
            else if (profile.IsFeeKnown && line.Fee != expectedFee)
            {
                found.Add(new(DiscrepancyKind.FeeMismatch, ReconciledOperation.Capture, line, ours, expectedFee));
            }
            else
            {
                matched++;
            }
        }

        var settledCaptures = dayLines.Concat(earlier)
            .Where(line => line.Type == SettlementLineType.Capture)
            .Select(line => line.AuthorizationId)
            .ToHashSet();
        found.AddRange(captures
            .Where(capture => capture.OnDay && !settledCaptures.Contains(capture.AuthorizationId))
            .Select(capture => new Found(DiscrepancyKind.MissingInSettlement, ReconciledOperation.Capture, null, capture)));

        // Refunds: exact matches first, so a mismatch is only reported when no exact match is left.
        var ourRefunds = refunds.ToList();
        var dayRefunds = dayLines.Where(line => line.Type == SettlementLineType.Refund).ToList();
        var unmatchedLines = new List<SettlementLine>();
        foreach (var line in dayRefunds)
        {
            if (Take(ourRefunds, refund => refund.AuthorizationId == line.AuthorizationId && refund.Amount == Amount(line)) is null)
            {
                unmatchedLines.Add(line);
            }
            else if (line.Fee != 0)
            {
                found.Add(new(DiscrepancyKind.FeeMismatch, ReconciledOperation.Refund, line, null, ExpectedFee: 0));
            }
            else
            {
                matched++;
            }
        }

        // A refund of the day the processor settled just before midnight.
        foreach (var line in earlier.Where(line => line.Type == SettlementLineType.Refund))
        {
            Take(ourRefunds, refund => refund.OnDay && refund.AuthorizationId == line.AuthorizationId && refund.Amount == Amount(line));
        }

        foreach (var line in unmatchedLines)
        {
            var other = Take(ourRefunds, refund => refund.AuthorizationId == line.AuthorizationId);
            found.Add(new(other is null ? DiscrepancyKind.MissingInOurRecords : DiscrepancyKind.AmountMismatch, ReconciledOperation.Refund, line, other));
        }

        found.AddRange(ourRefunds
            .Where(refund => refund.OnDay)
            .Select(refund => new Found(DiscrepancyKind.MissingInSettlement, ReconciledOperation.Refund, null, refund)));

        return new(dayLines.Count, matched, found);
    }

    /// <summary>
    /// What a discrepancy is once the orchestrator's payment for its authorization is known (D-035). A capture
    /// the orchestrator did not record, of a payment it has as not captured (voided, expired, still authorized,
    /// unknown), is a status mismatch: the processor moved money the orchestrator says it did not.
    /// </summary>
    /// <param name="payment">The payment with the discrepancy's authorization; null when there is none.</param>
    public static Found WithPayment(Found found, KnownPayment? payment)
    {
        ArgumentNullException.ThrowIfNull(found);
        return found is { Kind: DiscrepancyKind.MissingInOurRecords, Operation: ReconciledOperation.Capture }
            && payment is not null
            && payment.Status is not (PaymentStatus.Captured or PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded)
            ? found with { Kind = DiscrepancyKind.StatusMismatch, OurStatus = payment.Status }
            : found;
    }

    private static Money Amount(SettlementLine line) => new(line.Amount, line.Currency);

    private static RecordedOperation? Take(List<RecordedOperation> records, Func<RecordedOperation, bool> match)
    {
        var index = records.FindIndex(record => match(record));
        if (index < 0)
        {
            return null;
        }

        var taken = records[index];
        records.RemoveAt(index);
        return taken;
    }
}

/// <param name="Line">What the processor settled; null when it settled nothing.</param>
/// <param name="Ours">What the orchestrator recorded; null when it recorded nothing.</param>
/// <param name="OurStatus">For a status mismatch: the payment's status in the orchestrator's records.</param>
public sealed record Found(
    DiscrepancyKind Kind, ReconciledOperation Operation, SettlementLine? Line, RecordedOperation? Ours, long? ExpectedFee = null, PaymentStatus? OurStatus = null)
{
    public Guid AuthorizationId => Line?.AuthorizationId ?? Ours!.AuthorizationId;
}

public sealed record ReconciliationResult(int SettlementLines, int Matched, IReadOnlyList<Found> Discrepancies);
