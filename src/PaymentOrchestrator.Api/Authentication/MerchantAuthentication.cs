using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace PaymentOrchestrator.Api.Authentication;

/// <summary>
/// How a request is authenticated as a merchant (D-037): systems send the API key (<c>X-Api-Key</c>), the
/// panel sends its user's token (<c>Authorization: Bearer</c>). Both give the same <c>merchant_id</c> claim,
/// so every endpoint works with either.
/// </summary>
public static class MerchantAuthentication
{
    public const string SchemeName = "Merchant";

    public static AuthenticationBuilder AddMerchantAuthentication(this IServiceCollection services, IConfiguration configuration) =>
        services.AddAuthentication(SchemeName)
            .AddPolicyScheme(SchemeName, displayName: null, options => options.ForwardDefaultSelector = SchemeFor)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthentication.SchemeName, configureOptions: null)
            .AddPanelTokens(configuration);

    // A bearer token goes to the token scheme; anything else, no credentials included, to the API key one,
    // whose challenge (WWW-Authenticate: ApiKey) is what systems expect.
    private static string SchemeFor(HttpContext context) =>
        context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? JwtBearerDefaults.AuthenticationScheme
            : ApiKeyAuthentication.SchemeName;
}
