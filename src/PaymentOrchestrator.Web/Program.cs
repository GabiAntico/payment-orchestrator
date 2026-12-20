using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Web.Api;
using PaymentOrchestrator.Web.Components;
using PaymentOrchestrator.Web.Session;

var builder = WebApplication.CreateBuilder(args);

// Static server rendering: every page is HTML made on the server, and forms are plain posts (D-039).
builder.Services.AddRazorComponents();

builder.Services.AddOptions<PanelApiOptions>()
    .Bind(builder.Configuration.GetSection(PanelApiOptions.SectionName))
    .Validate(options => options.IsValid, "PanelApi needs an absolute BaseUrl and a PageSize from 1 to 100.")
    .ValidateOnStart();
builder.Services.AddHttpClient<PanelApiClient>((provider, client) =>
{
    client.BaseAddress = provider.GetRequiredService<IOptions<PanelApiOptions>>().Value.BaseUrl;
    client.Timeout = TimeSpan.FromSeconds(10);
});

// A person signs in with the API's token, kept in an encrypted, HTTP-only cookie (D-039).
builder.Services.AddAuthentication(PanelSession.Scheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = PanelSession.CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.LoginPath = "/sign-in";
        // The session ends with the token: the API has no refresh tokens (D-037).
        options.SlidingExpiration = false;
    });
// The keys that encrypt the session cookie and sign the antiforgery tokens. Kept in a directory when one is
// configured (a volume), so a restart or a second instance keeps people signed in; otherwise they live and die
// with the container (D-044).
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("PaymentOrchestrator.Web");
if (builder.Configuration[KeysDirectoryKey] is { Length: > 0 } keysDirectory)
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));
}

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHealthChecks();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// The pages show a merchant's payments and its API key: never framed by another site, never cached.
// Static files set their own cache headers after this.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "same-origin";
    headers.CacheControl = "no-store";
    await next(context);
});

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>();

app.MapGet("/", () => Results.LocalRedirect("/payments"));

// A form post with the antiforgery token: another site cannot sign a person out.
app.MapPost("/sign-out", async (HttpContext context, IAntiforgery antiforgery) =>
{
    if (!await antiforgery.IsRequestValidAsync(context))
    {
        return Results.Text("The form expired. Go back, reload the page and sign out again.", statusCode: StatusCodes.Status400BadRequest);
    }

    await PanelSession.SignOutAsync(context);
    return Results.LocalRedirect("/sign-in");
});

// Liveness: the panel answers. It does not check the API, so an API outage does not restart it.
app.MapHealthChecks("/health");

await app.RunAsync();

/// <summary>The panel's entry point.</summary>
public partial class Program
{
    /// <summary>The setting with the directory that keeps the Data Protection keys.</summary>
    public const string KeysDirectoryKey = "DataProtection:KeysDirectory";
}
