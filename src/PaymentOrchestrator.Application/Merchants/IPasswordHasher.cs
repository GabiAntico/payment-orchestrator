namespace PaymentOrchestrator.Application.Merchants;

/// <summary>Hashes panel passwords with a slow, salted algorithm (D-037).</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    /// <summary>
    /// Checks a password against its hash. With no hash (no user has that email), it does the same work
    /// against a hash of nothing and fails, so the answer takes as long and reveals no email.
    /// </summary>
    PasswordCheck Verify(string? passwordHash, string password);
}

public enum PasswordCheck
{
    Failed = 1,
    Succeeded,

    /// <summary>Right, but hashed with older settings: hash it again.</summary>
    SucceededRehashNeeded,
}
