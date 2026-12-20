using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Reconciliation;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Reconciliation;

internal sealed class ReconciliationRunRepository(PaymentOrchestratorDbContext context) : IReconciliationRunRepository
{
    public void Add(ReconciliationRun run) => context.Set<ReconciliationRun>().Add(run);

    public async Task<IReadOnlyCollection<DueReconciliation>> CompletedAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await context.Set<ReconciliationRun>()
            .Where(run => run.Day >= from && run.Day <= to)
            .Select(run => new DueReconciliation(run.Processor, run.Day))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MerchantDiscrepancy>> ListForMerchantAsync(
        Guid merchantId, DiscrepancyFilter filter, Guid? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var merchantDiscrepancies = OfMerchant(merchantId);
        var page = merchantDiscrepancies;
        if (filter.Kind is { } kind)
        {
            page = page.Where(row => row.Discrepancy.Kind == kind);
        }

        if (filter.Processor is { } processor)
        {
            page = page.Where(row => row.Processor == processor);
        }

        if (filter.From is { } from)
        {
            page = page.Where(row => row.Day >= from);
        }

        if (filter.To is { } to)
        {
            page = page.Where(row => row.Day <= to);
        }

        // Keyset paging: the rows after the cursor in the list's own order (day, then id, both descending).
        if (after is not null)
        {
            var cursor = await merchantDiscrepancies
                .Where(row => row.Discrepancy.Id == after)
                .Select(row => new { row.Day, row.Discrepancy.Id })
                .FirstOrDefaultAsync(cancellationToken);
            if (cursor is null)
            {
                return [];
            }

            page = page.Where(row => row.Day < cursor.Day || (row.Day == cursor.Day && row.Discrepancy.Id.CompareTo(cursor.Id) < 0));
        }

        var rows = await page
            .OrderByDescending(row => row.Day)
            .ThenByDescending(row => row.Discrepancy.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => row.ToResult())];
    }

    public async Task<MerchantDiscrepancy?> FindForMerchantAsync(Guid merchantId, Guid discrepancyId, CancellationToken cancellationToken) =>
        (await OfMerchant(merchantId).FirstOrDefaultAsync(row => row.Discrepancy.Id == discrepancyId, cancellationToken))?.ToResult();

    // A merchant's discrepancies with their runs. A discrepancy without a merchant (no payment has its
    // authorization) never matches.
    private IQueryable<DiscrepancyRow> OfMerchant(Guid merchantId) =>
        from discrepancy in context.Set<Discrepancy>().AsNoTracking()
        join run in context.Set<ReconciliationRun>() on discrepancy.RunId equals run.Id
        where discrepancy.MerchantId == merchantId
        select new DiscrepancyRow { Discrepancy = discrepancy, Processor = run.Processor, Day = run.Day, ReconciledAt = run.CompletedAt };

    // A query row EF Core can still filter and sort on; turned into the result once read.
    private sealed class DiscrepancyRow
    {
        public required Discrepancy Discrepancy { get; init; }

        public required string Processor { get; init; }

        public required DateOnly Day { get; init; }

        public required DateTimeOffset ReconciledAt { get; init; }

        public MerchantDiscrepancy ToResult() => new(Discrepancy, Processor, Day, ReconciledAt);
    }
}
