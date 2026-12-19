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
}

public enum ReconciledOperation
{
    Capture = 1,
    Refund,
}
