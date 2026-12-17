using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Merchants;

namespace PaymentOrchestrator.Api.Authentication;

public static class ApiKeyAuthentication
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "X-Api-Key";
    public const string MerchantIdClaim = "merchant_id";

    /// <summary>The merchant the request is authenticated as.</summary>
    public static Guid GetMerchantId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(MerchantIdClaim)
            ?? throw new InvalidOperationException("The request is not authenticated as a merchant."));
}

/// <summary>
/// Authenticates merchants by the <c>X-Api-Key</c> header (D-016). The key is never logged or echoed.
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    MerchantService merchants)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeyAuthentication.HeaderName, out var values))
        {
            // No key: anonymous. Endpoints that need a merchant answer 401 through the challenge.
            return AuthenticateResult.NoResult();
        }

        if (values.Count != 1 || await merchants.FindByApiKeyAsync(values[0], Context.RequestAborted) is not { } merchant)
        {
            return AuthenticateResult.Fail("Invalid API key.");
        }

        Claim[] claims = [new(ApiKeyAuthentication.MerchantIdClaim, merchant.Id.ToString())];
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        // An empty 401; the status code pages middleware turns it into problem details.
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = ApiKeyAuthentication.SchemeName;
        return Task.CompletedTask;
    }
}
