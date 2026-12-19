using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Processors;

/// <summary>
/// The simulators' settlement files, made from their own records (D-032, D-033): every capture and refund a
/// processor did on the day. Authorizations and voids move no money, so they are not settled. A capture
/// authorized with a settlement test token is settled wrong on purpose (D-035).
/// </summary>
internal sealed class SimulatedSettlementFiles(PaymentOrchestratorDbContext context) : ISettlementFiles
{
    /// <summary>How much an injected mistake adds to a capture's amount or fee: one unit, in minor units.</summary>
    public const long FaultAmount = 100;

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
        var faults = await FaultsAsync(processor, operations, cancellationToken);

        // Oldest first. At the same instant, a capture comes before a refund, which always follows its capture;
        // then the id, so the order is stable. Sorted here: SQL Server would sort the id by its last bytes.
        var ordered = operations.OrderBy(operation => operation.OccurredAt).ThenBy(operation => operation.Kind).ThenBy(operation => operation.Id);
        return SettlementFile.Format(ordered
            .Select(operation => Line(profile, operation, faults.GetValueOrDefault(operation.AuthorizationId)))
            .OfType<SettlementLine>());
    }

    // A capture's line, with the processor's mistake if it makes one; a refund's is always right.
    private static SettlementLine? Line(ProcessorProfile profile, SimulatorOperation operation, SettlementFault? fault)
    {
        if (operation.Kind == SimulatorOperationKind.Refund)
        {
            return new(operation.Id, operation.AuthorizationId, SettlementLineType.Refund, operation.Amount, operation.Currency, 0, operation.OccurredAt);
        }

        if (fault == SettlementFault.LeftOut)
        {
            return null;
        }

        var amount = operation.Amount + (fault == SettlementFault.WrongAmount ? FaultAmount : 0);
        var fee = profile.Fee(new Money(amount, operation.Currency)).Amount + (fault == SettlementFault.WrongFee ? FaultAmount : 0);
        return new(operation.Id, operation.AuthorizationId, SettlementLineType.Capture, amount, operation.Currency, fee, operation.OccurredAt);
    }

    // The mistakes the processor makes in settling these captures, by authorization.
    private async Task<Dictionary<Guid, SettlementFault?>> FaultsAsync(
        string processor, List<SimulatorOperation> operations, CancellationToken cancellationToken)
    {
        var captured = operations
            .Where(operation => operation.Kind == SimulatorOperationKind.Capture)
            .Select(operation => operation.AuthorizationId)
            .ToList();
        if (captured.Count == 0)
        {
            return new();
        }

        return await context.Set<SimulatorOperation>()
            .AsNoTracking()
            .Where(operation => operation.Processor == processor
                && operation.Kind == SimulatorOperationKind.Authorization
                && operation.Fault != null
                && captured.Contains(operation.AuthorizationId))
            .ToDictionaryAsync(operation => operation.AuthorizationId, operation => operation.Fault, cancellationToken);
    }
}
