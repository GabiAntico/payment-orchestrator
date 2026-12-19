using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Reconciliation;

/// <summary>The orchestrator's side of a reconciliation: read-only queries over its own records (D-034).</summary>
public interface IReconciliationRecords
{
    /// <summary>The captures of the processor's payments recorded in the window.</summary>
    Task<IReadOnlyList<RecordedOperation>> CapturesAsync(string processor, ReconciliationWindow window, CancellationToken cancellationToken);

    /// <summary>The refunds of the processor's payments recorded in the window.</summary>
    Task<IReadOnlyList<RecordedOperation>> RefundsAsync(string processor, ReconciliationWindow window, CancellationToken cancellationToken);

    /// <summary>The processor's payments with these authorizations, whatever happened to them.</summary>
    Task<IReadOnlyList<KnownPayment>> PaymentsAsync(string processor, IReadOnlyCollection<Guid> authorizationIds, CancellationToken cancellationToken);
}

/// <summary>
/// Which records a day's reconciliation reads: the day itself, and a margin on each side, because the two
/// sides record the same operation a moment apart and midnight can fall in between.
/// </summary>
public sealed record ReconciliationWindow(DateTimeOffset From, DateTimeOffset DayStart, DateTimeOffset DayEnd, DateTimeOffset To)
{
    public static ReconciliationWindow For(DateOnly day, TimeSpan margin)
    {
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return new(start - margin, start, start.AddDays(1), start.AddDays(1) + margin);
    }
}

/// <param name="OnDay">Recorded on the day itself, not in the margin around it.</param>
public sealed record RecordedOperation(Guid PaymentId, Guid MerchantId, Guid AuthorizationId, Money Amount, bool OnDay);

public sealed record KnownPayment(Guid PaymentId, Guid MerchantId, Guid AuthorizationId, PaymentStatus Status);
