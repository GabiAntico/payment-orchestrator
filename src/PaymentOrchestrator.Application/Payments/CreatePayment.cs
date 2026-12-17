using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public sealed record CreatePaymentCommand(Money Amount, string PaymentMethodToken)
{
    /// <summary>
    /// A SHA-256 of every field of the request, to recognize a different request that reuses an
    /// idempotency key. The amount and the currency are numbers, so the separator cannot be ambiguous.
    /// </summary>
    public string Fingerprint()
    {
        var canonical = string.Create(
            CultureInfo.InvariantCulture, $"{Amount.Amount}|{(int)Amount.Currency}|{PaymentMethodToken}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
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
