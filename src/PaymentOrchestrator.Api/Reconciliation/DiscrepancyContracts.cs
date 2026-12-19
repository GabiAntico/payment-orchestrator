using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Reconciliation;

namespace PaymentOrchestrator.Api.Reconciliation;

/// <summary>A difference between a processor's settlement file and the orchestrator's records, about one of the merchant's payments.</summary>
/// <param name="Processor">The processor whose file it was found in.</param>
/// <param name="Day">The settlement day (UTC) of that file.</param>
/// <param name="Kind">MissingInOurRecords, MissingInSettlement, AmountMismatch, FeeMismatch or StatusMismatch.</param>
/// <param name="Operation">Capture or Refund.</param>
/// <param name="ProcessorReference">The processor's own id for the operation; null when the processor did not settle it.</param>
/// <param name="ProcessorAmount">What the processor settled, in minor units; null when it settled nothing.</param>
/// <param name="OurAmount">What the orchestrator recorded, in minor units; null when it recorded nothing.</param>
/// <param name="ProcessorFee">For a fee mismatch: what the processor kept.</param>
/// <param name="ExpectedFee">For a fee mismatch: what its agreed rate gives.</param>
/// <param name="OurStatus">For a status mismatch: the payment's status in the orchestrator, for example Voided.</param>
/// <param name="ReconciledAt">When the day was reconciled.</param>
public sealed record DiscrepancyResponse(
    Guid Id,
    Guid PaymentId,
    string Processor,
    DateOnly Day,
    DiscrepancyKind Kind,
    ReconciledOperation Operation,
    Guid? ProcessorReference,
    long? ProcessorAmount,
    Currency? ProcessorCurrency,
    long? OurAmount,
    Currency? OurCurrency,
    long? ProcessorFee,
    long? ExpectedFee,
    PaymentStatus? OurStatus,
    DateTimeOffset ReconciledAt)
{
    public static DiscrepancyResponse From(MerchantDiscrepancy found)
    {
        ArgumentNullException.ThrowIfNull(found);
        var discrepancy = found.Discrepancy;

        // A discrepancy has a merchant only when the orchestrator knows its payment.
        var paymentId = discrepancy.PaymentId
            ?? throw new InvalidOperationException($"The discrepancy {discrepancy.Id} has a merchant but no payment.");
        return new(
            discrepancy.Id,
            paymentId,
            found.Processor,
            found.Day,
            discrepancy.Kind,
            discrepancy.Operation,
            discrepancy.ProcessorReference,
            discrepancy.ProcessorAmount,
            discrepancy.ProcessorCurrency,
            discrepancy.OurAmount,
            discrepancy.OurCurrency,
            discrepancy.ProcessorFee,
            discrepancy.ExpectedFee,
            discrepancy.OurStatus,
            found.ReconciledAt);
    }
}

/// <param name="Items">Newest settlement day first.</param>
/// <param name="NextAfter">Pass it as <c>after</c> for the next page; null on the last page.</param>
public sealed record DiscrepancyPage(IReadOnlyList<DiscrepancyResponse> Items, Guid? NextAfter);
