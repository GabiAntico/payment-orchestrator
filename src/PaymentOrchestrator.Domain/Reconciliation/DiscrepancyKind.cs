namespace PaymentOrchestrator.Domain.Reconciliation;

public enum DiscrepancyKind
{
    /// <summary>The processor settled a capture or refund the orchestrator did not record.</summary>
    MissingInOurRecords = 1,

    /// <summary>The orchestrator recorded a capture or refund the processor did not settle.</summary>
    MissingInSettlement,

    /// <summary>Both sides know the operation, with a different amount or currency.</summary>
    AmountMismatch,

    /// <summary>The processor kept a different fee than its agreed rate.</summary>
    FeeMismatch,

    /// <summary>
    /// The processor settled a capture of a payment the orchestrator has as not captured: voided, expired,
    /// still authorized or unknown. For example, a capture and a void that raced (D-020).
    /// </summary>
    StatusMismatch,
}

public enum ReconciledOperation
{
    Capture = 1,
    Refund,
}
