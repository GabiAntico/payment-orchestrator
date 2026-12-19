using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Domain.Reconciliation;

/// <summary>
/// One difference between a processor's settlement file and the orchestrator's records (D-034). What each
/// side said is kept as it was, so it can be checked by hand.
/// </summary>
public sealed class Discrepancy
{
    // For EF Core, which creates the object and then sets its properties.
    private Discrepancy()
    {
    }

    public Discrepancy(
        DiscrepancyKind kind,
        ReconciledOperation operation,
        Guid authorizationId,
        Guid? paymentId,
        Guid? merchantId,
        Guid? processorReference,
        Money? processorAmount,
        Money? ourAmount,
        long? processorFee,
        long? expectedFee,
        PaymentStatus? ourStatus = null)
    {
        Id = Guid.CreateVersion7();
        Kind = kind;
        Operation = operation;
        AuthorizationId = authorizationId;
        PaymentId = paymentId;
        MerchantId = merchantId;
        ProcessorReference = processorReference;
        ProcessorAmount = processorAmount?.Amount;
        ProcessorCurrency = processorAmount?.Currency;
        OurAmount = ourAmount?.Amount;
        OurCurrency = ourAmount?.Currency;
        ProcessorFee = processorFee;
        ExpectedFee = expectedFee;
        OurStatus = ourStatus;
    }

    public Guid Id { get; private set; }

    public Guid RunId { get; private set; }

    public DiscrepancyKind Kind { get; private set; }

    public ReconciledOperation Operation { get; private set; }

    /// <summary>The authorization at the processor: the payment's processor reference.</summary>
    public Guid AuthorizationId { get; private set; }

    /// <summary>The payment with that authorization; null when the orchestrator has none.</summary>
    public Guid? PaymentId { get; private set; }

    /// <summary>Whose payment it is, so each merchant sees only its own (plan PR 12e).</summary>
    public Guid? MerchantId { get; private set; }

    /// <summary>The processor's own id for the operation; null when the processor did not settle it.</summary>
    public Guid? ProcessorReference { get; private set; }

    public long? ProcessorAmount { get; private set; }

    public Currency? ProcessorCurrency { get; private set; }

    public long? OurAmount { get; private set; }

    public Currency? OurCurrency { get; private set; }

    /// <summary>For a fee mismatch: what the processor kept, and what its agreed rate gives.</summary>
    public long? ProcessorFee { get; private set; }

    public long? ExpectedFee { get; private set; }

    /// <summary>For a status mismatch: the payment's status in the orchestrator's records.</summary>
    public PaymentStatus? OurStatus { get; private set; }
}
