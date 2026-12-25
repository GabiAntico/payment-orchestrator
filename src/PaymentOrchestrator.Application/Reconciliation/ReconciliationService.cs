using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Reconciliation;

namespace PaymentOrchestrator.Application.Reconciliation;

/// <summary>Reconciles each processor's settlement files with the orchestrator's records (D-034).</summary>
public sealed class ReconciliationService(
    ISettlementFiles settlementFiles,
    IReconciliationRecords records,
    IReconciliationRunRepository runs,
    ProcessorRouter processors,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    /// <summary>
    /// How far apart the two sides may record one operation. Far more than the processor calls take (30
    /// seconds at most), so a capture saved just after midnight is never reported as missing.
    /// </summary>
    public static readonly TimeSpan Margin = TimeSpan.FromHours(1);

    /// <summary>
    /// The processors' days not reconciled yet, oldest first, from <paramref name="lookbackDays"/> days ago.
    /// A day is due once it ended more than <see cref="Margin"/> ago: until then its records may still change.
    /// </summary>
    public async Task<IReadOnlyList<DueReconciliation>> FindDueAsync(
        DueReconciliation? after, int batchSize, int lookbackDays, CancellationToken cancellationToken)
    {
        var lastDay = DateOnly.FromDateTime((timeProvider.GetUtcNow() - Margin).UtcDateTime).AddDays(-1);
        var firstDay = lastDay.AddDays(1 - lookbackDays);
        var completed = (await runs.CompletedAsync(firstDay, lastDay, cancellationToken)).ToHashSet();

        var due =
            from offset in Enumerable.Range(0, lookbackDays)
            from profile in processors.Profiles
            where profile.PublishesSettlementFiles
            let candidate = new DueReconciliation(profile.Name, firstDay.AddDays(offset))
            where !completed.Contains(candidate)
            orderby candidate.Day, candidate.Processor
            select candidate;

        return after is null
            ? [.. due.Take(batchSize)]
            : [.. due.Where(candidate => (candidate.Day, candidate.Processor).CompareTo((after.Day, after.Processor)) > 0).Take(batchSize)];
    }

    /// <summary>
    /// Reconciles one processor's day and saves the result. False when it was already reconciled (by
    /// another instance at the same moment).
    /// </summary>
    /// <exception cref="FormatException">The settlement file does not follow the format: nothing is saved, and it is tried again later.</exception>
    public async Task<bool> ReconcileAsync(DueReconciliation due, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(due);
        var profile = processors.Find(due.Processor)?.Profile
            ?? throw new InvalidOperationException($"There is no processor '{due.Processor}'.");
        var window = ReconciliationWindow.For(due.Day, Margin);

        var dayLines = await LinesAsync(due.Processor, due.Day, cancellationToken);
        var previousDayLines = await LinesAsync(due.Processor, due.Day.AddDays(-1), cancellationToken);
        var captures = await records.CapturesAsync(due.Processor, window, cancellationToken);
        var refunds = await records.RefundsAsync(due.Processor, window, cancellationToken);
        var result = Reconciler.Compare(profile, window, dayLines, previousDayLines, captures, refunds);

        // Payments the orchestrator knows by their authorization, but whose operation it did not record.
        var unknown = result.Discrepancies.Where(found => found.Ours is null).Select(found => found.AuthorizationId).Distinct().ToList();
        var payments = unknown.Count == 0
            ? new Dictionary<Guid, KnownPayment>()
            : (await records.PaymentsAsync(due.Processor, unknown, cancellationToken)).ToDictionary(payment => payment.AuthorizationId);

        var discrepancies = result.Discrepancies.Select(reported =>
        {
            var payment = payments.GetValueOrDefault(reported.AuthorizationId);
            var found = Reconciler.WithPayment(reported, payment);
            return new Discrepancy(
                found.Kind,
                found.Operation,
                found.AuthorizationId,
                found.Ours?.PaymentId ?? payment?.PaymentId,
                found.Ours?.MerchantId ?? payment?.MerchantId,
                found.Line?.Reference,
                found.Line is null ? null : new Money(found.Line.Amount, found.Line.Currency),
                found.Ours?.Amount,
                found.Kind == DiscrepancyKind.FeeMismatch ? found.Line?.Fee : null,
                found.ExpectedFee,
                found.OurStatus);
        });

        runs.Add(ReconciliationRun.Complete(due.Processor, due.Day, result.SettlementLines, result.Matched, discrepancies, timeProvider.GetUtcNow()));
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (UniqueConstraintViolationException)
        {
            return false;
        }
    }

    private async Task<IReadOnlyList<SettlementLine>> LinesAsync(string processor, DateOnly day, CancellationToken cancellationToken) =>
        SettlementFile.Parse(await settlementFiles.GetAsync(processor, day, cancellationToken)
            ?? throw new InvalidOperationException($"The processor '{processor}' has no settlement files."));
}
