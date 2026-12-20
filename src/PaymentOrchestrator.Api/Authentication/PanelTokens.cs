using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Api.Authentication;

/// <summary>The panel's access tokens (D-037). Configured in the <c>PanelTokens</c> section.</summary>
public sealed class PanelTokenOptions
{
    public const string SectionName = "PanelTokens";

    /// <summary>HMAC-SHA256 needs a key of at least 256 bits.</summary>
    public const int MinSigningKeyBytes = 32;

    public string Issuer { get; set; } = "payment-orchestrator";

    public string Audience { get; set; } = "payment-orchestrator-panel";

    /// <summary>How long a token is valid. There are no refresh tokens: the panel signs in again.</summary>
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Base64 of at least 32 random bytes; a secret, set through the environment. Required outside
    /// Development; in Development a missing key is made at startup, so tokens end with the process.
    /// </summary>
    public string? SigningKey { get; set; }

    internal bool HasValidKey => SigningKey is not null && KeyBytes(SigningKey) is { Length: >= MinSigningKeyBytes };

    internal static byte[]? KeyBytes(string key)
    {
        var buffer = new byte[key.Length];
        return Convert.TryFromBase64String(key, buffer, out var written) ? buffer[..written] : null;
    }
}

/// <summary>The key that signs the panel's tokens and checks them, the same one in both directions.</summary>
public sealed class PanelSigningKey(SymmetricSecurityKey key)
{
    public SymmetricSecurityKey Key { get; } = key;

    internal static PanelSigningKey From(PanelTokenOptions options) =>
        new(new SymmetricSecurityKey(options.SigningKey is null
            ? RandomNumberGenerator.GetBytes(PanelTokenOptions.MinSigningKeyBytes)
            : PanelTokenOptions.KeyBytes(options.SigningKey)!));
}

/// <summary>A signed token for one panel user, and when it ends.</summary>
public sealed record PanelToken(string AccessToken, DateTimeOffset ExpiresAt);

/// <summary>Issues the panel's tokens: a JWT with the user, its merchant and its email, signed with HMAC-SHA256.</summary>
public sealed class PanelTokenIssuer(PanelSigningKey key, IOptions<PanelTokenOptions> options, TimeProvider timeProvider)
{
    private static readonly JsonWebTokenHandler Handler = new();

    public PanelToken Issue(PanelUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var now = timeProvider.GetUtcNow();
        var expiresAt = now + options.Value.Lifetime;
        var token = Handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Value.Issuer,
            Audience = options.Value.Audience,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [ApiKeyAuthentication.MerchantIdClaim] = user.MerchantId.ToString(),
                [JwtRegisteredClaimNames.Email] = user.Email,
            },
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(key.Key, SecurityAlgorithms.HmacSha256),
        });

        return new PanelToken(token, expiresAt);
    }
}

public static class PanelTokenRegistration
{
    /// <summary>Accepts the panel's tokens in <c>Authorization: Bearer</c>, next to the API key scheme.</summary>
    public static AuthenticationBuilder AddPanelTokens(this AuthenticationBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        services.AddOptions<PanelTokenOptions>()
            .Bind(configuration.GetSection(PanelTokenOptions.SectionName))
            .Validate(options => options.Lifetime > TimeSpan.Zero && options.Lifetime <= TimeSpan.FromDays(1), "PanelTokens:Lifetime must be positive and at most a day.")
            .Validate<IHostEnvironment>(
                (options, environment) => options.HasValidKey || (options.SigningKey is null && environment.IsDevelopment()),
                "PanelTokens:SigningKey must be the base64 of at least 32 random bytes (it may be left out in Development only).")
            .ValidateOnStart();
        services.AddSingleton(provider => PanelSigningKey.From(provider.GetRequiredService<IOptions<PanelTokenOptions>>().Value));
        services.AddSingleton<PanelTokenIssuer>();

        builder.AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<PanelSigningKey, IOptions<PanelTokenOptions>, TimeProvider>((jwt, key, options, timeProvider) =>
            {
                // Claims keep their JWT names ("sub", "merchant_id"), as they were issued.
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = options.Value.Issuer,
                    ValidAudience = options.Value.Audience,
                    IssuerSigningKey = key.Key,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    RequireExpirationTime = true,

                    // On the application's clock, so tests can move time, and with no leeway: issuer and
                    // validator are the same process.
                    LifetimeValidator = (notBefore, expires, _, _) =>
                        expires is { } end
                        && timeProvider.GetUtcNow().UtcDateTime < end
                        && (notBefore is not { } start || start <= timeProvider.GetUtcNow().UtcDateTime),
                };
            });

        return builder;
    }
}
