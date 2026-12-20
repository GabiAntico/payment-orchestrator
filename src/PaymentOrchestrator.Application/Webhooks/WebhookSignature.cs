using System.Security.Cryptography;
using System.Text;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Application.Webhooks;

/// <summary>
/// Signs deliveries as the Standard Webhooks specification says (standardwebhooks.com), so a merchant can
/// verify them with any of its libraries: HMAC-SHA256 of <c>{id}.{timestamp}.{body}</c>, keyed with the
/// secret's bytes, in base64 after <c>v1,</c>.
/// </summary>
public static class WebhookSignature
{
    public static string Sign(string secret, string messageId, long timestamp, string body)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (!secret.StartsWith(WebhookEndpoint.SecretPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"A secret starts with {WebhookEndpoint.SecretPrefix}.", nameof(secret));
        }

        var key = Convert.FromBase64String(secret[WebhookEndpoint.SecretPrefix.Length..]);
        var signed = Encoding.UTF8.GetBytes($"{messageId}.{timestamp}.{body}");

        return "v1," + Convert.ToBase64String(HMACSHA256.HashData(key, signed));
    }
}
