using System.Globalization;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

/// <param name="Reference">The merchant's own id for what is paid, such as an order number; optional.</param>
public sealed record CreatePaymentCommand(Money Amount, string PaymentMethodToken, string? Reference = null)
{
    /// <summary>
    /// A SHA-256 of every field of the request, to recognize a different request that reuses an
    /// idempotency key.
    /// </summary>
    /// <remarks>
    /// Without a reference it is the fingerprint of 1.2.0 and earlier: a key saved before the reference existed
    /// still matches its retries. With one, the form starts with <c>v2</c>, which no earlier form can (they start
    /// with the amount's digits), and every text field is length-prefixed, so no two requests share a form.
    /// </remarks>
    public string Fingerprint()
    {
        var canonical = Reference is null
            ? string.Create(CultureInfo.InvariantCulture, $"{Amount.Amount}|{(int)Amount.Currency}|{PaymentMethodToken}")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"v2|{Amount.Amount}|{(int)Amount.Currency}|{PaymentMethodToken.Length}:{PaymentMethodToken}|{Reference.Length}:{Reference}");
        return RequestFingerprint.Of(canonical);
    }
}

public enum CreatePaymentStatus
{
    /// <summary>A new payment, sent to the processor.</summary>
    Created = 1,

    /// <summary>A retry of a finished request: its payment, with nothing charged again.</summary>
    Replayed,

    /// <summary>A request with the same key is still being processed.</summary>
    KeyInUse,

    /// <summary>The key was already used for a different request.</summary>
    KeyReusedWithDifferentRequest,
}

/// <param name="Payment">The payment, when <paramref name="Status"/> is Created or Replayed.</param>
public sealed record CreatePaymentResult(CreatePaymentStatus Status, Payment? Payment = null);
