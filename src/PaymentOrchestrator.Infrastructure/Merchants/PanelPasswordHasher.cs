using Microsoft.AspNetCore.Identity;
using PaymentOrchestrator.Application.Merchants;

namespace PaymentOrchestrator.Infrastructure.Merchants;

/// <summary>
/// ASP.NET Core Identity's password hasher on its own, without the rest of Identity (D-037): PBKDF2 with
/// HMAC-SHA512, a random 128-bit salt and 100,000 iterations, all kept in the hash with a format marker. A
/// hash made with older settings still verifies, and is reported for rehashing.
/// </summary>
internal sealed class PanelPasswordHasher : IPasswordHasher
{
    // The hasher ignores the user it is given; it is only part of Identity's signature.
    private static readonly object NoUser = new();

    private readonly PasswordHasher<object> inner = new();

    // A hash to check against when no user has the email, so that answer takes as long as a wrong password.
    private readonly Lazy<string> hashOfNothing;

    public PanelPasswordHasher() => hashOfNothing = new(() => inner.HashPassword(NoUser, Guid.NewGuid().ToString()));

    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        return inner.HashPassword(NoUser, password);
    }

    public PasswordCheck Verify(string? passwordHash, string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (passwordHash is null)
        {
            inner.VerifyHashedPassword(NoUser, hashOfNothing.Value, password);
            return PasswordCheck.Failed;
        }

        try
        {
            return inner.VerifyHashedPassword(NoUser, passwordHash, password) switch
            {
                PasswordVerificationResult.Success => PasswordCheck.Succeeded,
                PasswordVerificationResult.SuccessRehashNeeded => PasswordCheck.SucceededRehashNeeded,
                _ => PasswordCheck.Failed,
            };
        }
        catch (FormatException)
        {
            // Not base64, so not a hash this hasher made: no password matches it.
            return PasswordCheck.Failed;
        }
    }
}
