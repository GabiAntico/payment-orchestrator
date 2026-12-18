using System.Security.Cryptography;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Domain.Webhooks;

/// <summary>
/// Where a merchant receives its payment events, and the secret their signatures are made with (D-029).
/// One per merchant.
/// </summary>
public sealed class WebhookEndpoint
{
    public const int MaxUrlLength = 500;

    /// <summary>The Standard Webhooks prefix: the rest of the secret is 32 random bytes in base64.</summary>
    public const string SecretPrefix = "whsec_";

    private const int SecretBytes = 32;

    // For EF Core, which creates the object and then sets its properties.
    private WebhookEndpoint()
    {
        Url = string.Empty;
        Secret = string.Empty;
    }

    private WebhookEndpoint(Guid merchantId, Uri url, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7(now);
        MerchantId = merchantId;
        Url = Checked(url);
        Secret = SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(SecretBytes));
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid MerchantId { get; private set; }

    /// <summary>An absolute http or https URL. Which hosts and schemes are allowed is the application's rule.</summary>
    public string Url { get; private set; }

    /// <summary>
    /// The key the deliveries are signed with. It must be readable to sign, so it cannot be hashed like an
    /// API key; it is shown to the merchant once, when the endpoint is created.
    /// </summary>
    public string Secret { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>A new endpoint, with a new random secret.</summary>
    /// <exception cref="DomainException">The URL is not an absolute http or https URL.</exception>
    public static WebhookEndpoint Create(Guid merchantId, Uri url, DateTimeOffset now)
    {
        if (merchantId == Guid.Empty)
        {
            throw new ArgumentException("A webhook endpoint belongs to a merchant.", nameof(merchantId));
        }

        return new WebhookEndpoint(merchantId, url, now);
    }

    /// <summary>Sends the events somewhere else. The secret stays: the merchant's verification keeps working.</summary>
    /// <exception cref="DomainException">The URL is not an absolute http or https URL.</exception>
    public void ChangeUrl(Uri url, DateTimeOffset now)
    {
        Url = Checked(url);
        UpdatedAt = now;
    }

    private static string Checked(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
        {
            throw new DomainException(DomainErrorCodes.InvalidWebhookUrl, "The URL must be an absolute http or https URL.");
        }

        // Credentials in a URL would be stored and logged in clear.
        if (url.UserInfo.Length > 0)
        {
            throw new DomainException(DomainErrorCodes.InvalidWebhookUrl, "The URL cannot contain a user name or password.");
        }

        var value = url.AbsoluteUri;
        if (value.Length > MaxUrlLength)
        {
            throw new DomainException(DomainErrorCodes.InvalidWebhookUrl, $"The URL cannot be longer than {MaxUrlLength} characters.");
        }

        return value;
    }
}
