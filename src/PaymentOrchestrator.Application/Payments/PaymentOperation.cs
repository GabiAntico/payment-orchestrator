using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public enum PaymentOperationStatus
{
    /// <summary>The processor confirmed the operation and the payment was saved.</summary>
    Done = 1,

    /// <summary>The merchant has no payment with that id.</summary>
    NotFound,

    /// <summary>The processor did not confirm it. Nothing changed; a retry is safe.</summary>
    ProcessorUnavailable,
}

/// <param name="Payment">The changed payment, when <paramref name="Status"/> is Done.</param>
public sealed record PaymentOperationResult(PaymentOperationStatus Status, Payment? Payment = null);
