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
}
