using System.Security.Cryptography;
using System.Text;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>
/// A SHA-256 of every field of a request, to recognize a different request that reuses an
/// idempotency key. Each kind of request starts its canonical form with its own fields, so a
/// payment and a refund can never have the same fingerprint.
/// </summary>
internal static class RequestFingerprint
{
    public static string Of(string canonical) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
}
