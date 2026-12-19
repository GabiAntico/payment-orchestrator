namespace PaymentOrchestrator.Domain.Merchants;

/// <summary>
/// A person who signs in to a merchant's panel with an email and a password (D-037). Systems call the API
/// with the merchant's API key; people use the panel. Only a slow, salted hash of the password is kept.
/// </summary>
public sealed class PanelUser
{
    /// <summary>The longest address SMTP allows.</summary>
    public const int MaxEmailLength = 254;

    public const int MinPasswordLength = 12;

    /// <summary>Hashing is slow on purpose, so a very long password would make every sign-in expensive.</summary>
    public const int MaxPasswordLength = 128;

    public const int MaxPasswordHashLength = 256;

    // Used by Create and by EF Core, which binds constructor parameters to properties by name.
    private PanelUser(Guid id, Guid merchantId, string email, string passwordHash, DateTimeOffset createdAt)
    {
        Id = id;
        MerchantId = merchantId;
        Email = email;
        PasswordHash = passwordHash;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid MerchantId { get; private set; }

    /// <summary>Trimmed and in lowercase: one account per address, however it is typed.</summary>
    public string Email { get; private set; }

    /// <summary>The password, hashed by the application (PBKDF2, salted). The password itself is never stored.</summary>
    public string PasswordHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <exception cref="ArgumentException">The email is not an address, or the hash is blank or too long.</exception>
    public static PanelUser Create(Guid merchantId, string email, string passwordHash, DateTimeOffset now)
    {
        var normalized = NormalizeEmail(email);
        if (normalized.Length > MaxEmailLength || normalized.IndexOf('@', StringComparison.Ordinal) is < 1 || normalized[^1] == '@')
        {
            throw new ArgumentException("The email must be an address of at most 254 characters.", nameof(email));
        }

        return new PanelUser(Guid.CreateVersion7(now), merchantId, normalized, CheckedHash(passwordHash), now);
    }

    /// <summary>The form every email is stored and looked up in.</summary>
    public static string NormalizeEmail(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        return email.Trim().ToLowerInvariant();
    }

    /// <summary>Replaces the hash with a stronger one of the same password, when the hashing settings improve.</summary>
    public void UpgradePasswordHash(string passwordHash) => PasswordHash = CheckedHash(passwordHash);

    private static string CheckedHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(passwordHash.Length, MaxPasswordHashLength, nameof(passwordHash));
        return passwordHash;
    }
}
