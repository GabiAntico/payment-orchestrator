namespace PaymentOrchestrator.Domain.Merchants;

/// <summary>A business that takes payments through the orchestrator. It calls the API with its API key.</summary>
public sealed class Merchant
{
    public const int MaxNameLength = 100;

    // Used by Register and by EF Core, which binds constructor parameters to properties by name.
    private Merchant(Guid id, string name, string apiKeyHash, string apiKeyHint, DateTimeOffset createdAt)
    {
        Id = id;
        Name = name;
        ApiKeyHash = apiKeyHash;
        ApiKeyHint = apiKeyHint;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    /// <summary>SHA-256 of the API key. The key itself is never stored: it is shown once, at registration.</summary>
    public string ApiKeyHash { get; private set; }

    /// <summary>The first characters of the API key, to tell keys apart without revealing them.</summary>
    public string ApiKeyHint { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Registers a merchant and issues its API key.</summary>
    /// <exception cref="ArgumentException">The name is blank or longer than <see cref="MaxNameLength"/>.</exception>
    public static RegisteredMerchant Register(string name, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(name);
        var trimmedName = name.Trim();
        if (trimmedName.Length is 0 or > MaxNameLength)
        {
            throw new ArgumentException($"The merchant name must have between 1 and {MaxNameLength} characters.", nameof(name));
        }

        var apiKey = ApiKey.Generate();

        // Version 7 GUIDs start with a timestamp, so new rows go to the end of the primary key index.
        var merchant = new Merchant(Guid.CreateVersion7(now), trimmedName, ApiKey.Hash(apiKey), ApiKey.Hint(apiKey), now);

        return new RegisteredMerchant(merchant, apiKey);
    }
}

/// <summary>
/// A merchant that was just registered, with its API key in clear: the only moment the key exists
/// outside the merchant's own systems.
/// </summary>
public sealed record RegisteredMerchant(Merchant Merchant, string ApiKey);
