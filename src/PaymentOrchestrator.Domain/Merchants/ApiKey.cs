using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace PaymentOrchestrator.Domain.Merchants;

/// <summary>
/// A merchant's credential for the API: <c>po_test_</c> followed by 32 random bytes (256 bits) in
/// base64url. Only its SHA-256 hash is stored (D-016).
/// </summary>
/// <remarks>
/// A fast hash is enough, unlike for passwords: the key is random and long, so it cannot be guessed,
/// and nobody can recover it from the hash by trying candidates.
/// </remarks>
public static class ApiKey
{
    /// <summary>Marks the string as one of our keys, for people and for secret scanners. "test": every processor is simulated.</summary>
    public const string Prefix = "po_test_";

    /// <summary>How many leading characters are kept in clear, so a merchant can tell which key is in use.</summary>
    public const int HintLength = 12;

    /// <summary>Length of the stored hash: SHA-256 in hexadecimal.</summary>
    public const int HashLength = 64;

    private const int SecretBytes = 32;
    private static readonly int KeyLength = Prefix.Length + Base64Url.GetEncodedLength(SecretBytes);

    public static string Generate() =>
        Prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));

    /// <summary>Cheap shape check, so obviously wrong keys never reach the database.</summary>
    public static bool IsWellFormed(string? value) =>
        value is not null && value.Length == KeyLength && value.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Hash(string apiKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));

    public static string Hint(string apiKey) => apiKey[..HintLength];
}
