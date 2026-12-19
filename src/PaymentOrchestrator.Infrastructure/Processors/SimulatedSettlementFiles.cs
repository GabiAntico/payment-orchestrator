using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Processors;

/// <summary>
/// The simulators' settlement files, made from their own records (D-032, D-033): every capture and refund a
/// processor did on the day. Authorizations and voids move no money, so they are not settled.
/// </summary>
internal sealed class SimulatedSettlementFiles(PaymentOrchestratorDbContext context) : ISettlementFiles
{
    public async Task<string?> GetAsync(string processor, DateOnly day, CancellationToken cancellationToken)
    {
        var profile = SimulatedProcessors.All.SingleOrDefault(candidate => candidate.Name == processor);
        if (profile is null)
        {
            return null;
        }

        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = start.AddDays(1);
        var operations = await context.Set<SimulatorOperation>()
            .AsNoTracking()
            .Where(operation => operation.Processor == processor
                && (operation.Kind == SimulatorOperationKind.Capture || operation.Kind == SimulatorOperationKind.Refund)
                && operation.OccurredAt >= start
                && operation.OccurredAt < end)
            .ToListAsync(cancellationToken);

        // Oldest first. At the same instant, a capture comes before a refund, which always follows its capture;
        // then the id, so the order is stable. Sorted here: SQL Server would sort the id by its last bytes.
        var ordered = operations.OrderBy(operation => operation.OccurredAt).ThenBy(operation => operation.Kind).ThenBy(operation => operation.Id);
        return SettlementFile.Format(ordered.Select(operation => new SettlementLine(
            operation.Id,
            operation.AuthorizationId,
            operation.Kind == SimulatorOperationKind.Capture ? SettlementLineType.Capture : SettlementLineType.Refund,
            operation.Amount,
            operation.Currency,
            operation.Kind == SimulatorOperationKind.Capture ? profile.Fee(new Money(operation.Amount, operation.Currency)).Amount : 0,
            operation.OccurredAt)));
    }
}
