using System.Globalization;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public sealed record RefundPaymentCommand(Guid PaymentId, Money Amount)
{
    /// <summary>A fingerprint of the refund, to recognize a different request that reuses its key.</summary>
    public string Fingerprint() =>
        RequestFingerprint.Of(string.Create(
            CultureInfo.InvariantCulture, $"refund|{PaymentId:N}|{Amount.Amount}|{(int)Amount.Currency}"));
}

public enum RefundPaymentStatus
{
    /// <summary>The processor confirmed the refund and it was saved.</summary>
    Created = 1,

    /// <summary>A retry of a refund already made with this key: the same refund, nothing refunded again.</summary>
    Replayed,

    /// <summary>The merchant has no payment with that id.</summary>
    NotFound,

    /// <summary>A request with the same key is being saved right now.</summary>
    KeyInUse,

    /// <summary>The key was already used for a different request.</summary>
    KeyReusedWithDifferentRequest,

    /// <summary>The processor did not confirm it. Nothing changed; a retry with the same key is safe.</summary>
    ProcessorUnavailable,
}

/// <param name="Payment">The refunded payment, when <paramref name="Status"/> is Created or Replayed.</param>
/// <param name="Refund">The refund, when <paramref name="Status"/> is Created or Replayed.</param>
public sealed record RefundPaymentResult(RefundPaymentStatus Status, Payment? Payment = null, PaymentRefund? Refund = null);
