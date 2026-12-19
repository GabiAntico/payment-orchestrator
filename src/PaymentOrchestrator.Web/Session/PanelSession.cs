using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components;
using PaymentOrchestrator.Web.Api;

namespace PaymentOrchestrator.Web.Session;

/// <summary>
/// A signed-in person: an encrypted cookie that holds the API's access token. The token never reaches the
/// browser's scripts (D-039).
/// </summary>
public static class PanelSession
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string CookieName = "po_panel";
    public const string MerchantIdClaim = "merchant_id";

    private const string AccessTokenName = "access_token";

    /// <summary>Signs the person in until the token expires: then the API would refuse it anyway.</summary>
    public static Task SignInAsync(HttpContext context, PanelToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(token);
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.Name, token.Email),
                new Claim(MerchantIdClaim, token.MerchantId.ToString("D", CultureInfo.InvariantCulture)),
            ],
            Scheme);
        var properties = new AuthenticationProperties { ExpiresUtc = token.ExpiresAt, AllowRefresh = false };
        properties.StoreTokens([new AuthenticationToken { Name = AccessTokenName, Value = token.AccessToken }]);
        return context.SignInAsync(Scheme, new ClaimsPrincipal(identity), properties);
    }

    public static Task<string?> AccessTokenAsync(HttpContext context) => context.GetTokenAsync(Scheme, AccessTokenName);

    public static Task SignOutAsync(HttpContext context) => context.SignOutAsync(Scheme);

    /// <summary>
    /// For a token the API no longer accepts (expired, or a new signing key): signs the person out and sends them
    /// to sign in, and back to this page afterwards.
    /// </summary>
    public static async Task SignInAgainAsync(HttpContext context, NavigationManager navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        await SignOutAsync(context);
        navigation.NavigateTo($"/sign-in?returnUrl={Uri.EscapeDataString("/" + navigation.ToBaseRelativePath(navigation.Uri))}");
    }
}
