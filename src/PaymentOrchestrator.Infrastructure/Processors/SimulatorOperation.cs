using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Infrastructure.Processors;

internal enum SimulatorOperationKind
{
    Authorization = 1,
    Capture,
    Void,
    Refund,
}

/// <summary>
/// A mistake a simulated processor makes in settling a capture, injected with a test token so the demo
/// has discrepancies to find (D-035). The processor's records stay right; only its settlement file is wrong.
/// </summary>
internal enum SettlementFault
{
    /// <summary>The capture is left out of the file: missing in settlement.</summary>
    LeftOut = 1,

    /// <summary>The capture is settled for <see cref="SimulatedSettlementFiles.FaultAmount"/> more: an amount mismatch.</summary>
    WrongAmount,

    /// <summary>The capture's fee is <see cref="SimulatedSettlementFiles.FaultAmount"/> more than the agreed rate: a fee mismatch.</summary>
    WrongFee,
}

/// <summary>
/// Something a simulated processor did, in its own records (D-032). A real processor keeps these in its own
/// database; the simulators keep them in tables of their own, written in their own transactions, apart from
/// the orchestrator's. They answer status queries and produce the settlement files (D-033).
/// </summary>
internal sealed class SimulatorOperation
{
    public const int MaxProcessorLength = 20;

    /// <summary>
    /// For refunds, the merchant's key: the processor does each refund of a payment once per key. Empty for
    /// the other kinds, which happen at most once per authorization.
    /// </summary>
    public const int MaxKeyLength = 255;

    public const int MaxReasonLength = 100;

    // For EF Core, which creates the object and then sets its properties.
    private SimulatorOperation()
    {
        Processor = string.Empty;
        Key = string.Empty;
    }

    private SimulatorOperation(
        string processor,
        SimulatorOperationKind kind,
        Guid authorizationId,
        string key,
        Money amount,
        bool approved,
        string? reason,
        SettlementFault? fault,
        DateTimeOffset now)
    {
        Id = Guid.CreateVersion7(now);
        Processor = processor;
        Kind = kind;
        AuthorizationId = authorizationId;
        Key = key;
        Amount = amount.Amount;
        Currency = amount.Currency;
        Approved = approved;
        Reason = reason;
        Fault = fault;
        OccurredAt = now;
    }

    public Guid Id { get; private set; }

    public string Processor { get; private set; }

    public SimulatorOperationKind Kind { get; private set; }

    /// <summary>The authorization the operation is about: the id of the attempt it was sent with.</summary>
    public Guid AuthorizationId { get; private set; }

    public string Key { get; private set; }

    public long Amount { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>False only for a declined authorization.</summary>
    public bool Approved { get; private set; }

    /// <summary>Why an authorization was declined.</summary>
    public string? Reason { get; private set; }

    /// <summary>For an authorization: the mistake the processor will make in settling its capture, if any.</summary>
    public SettlementFault? Fault { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static SimulatorOperation Authorization(
        string processor, Guid attemptId, Money amount, bool approved, string? reason, DateTimeOffset now, SettlementFault? fault = null) =>
        new(processor, SimulatorOperationKind.Authorization, attemptId, string.Empty, amount, approved, reason, fault, now);

    public static SimulatorOperation Of(
        string processor, SimulatorOperationKind kind, Guid authorizationId, Money amount, DateTimeOffset now, string key = "") =>
        new(processor, kind, authorizationId, key, amount, approved: true, reason: null, fault: null, now);
}
