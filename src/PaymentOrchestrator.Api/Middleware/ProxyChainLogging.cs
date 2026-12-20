using System.Security.Cryptography;
using System.Text;

namespace PaymentOrchestrator.Api.Middleware;

/// <summary>
/// A diagnostic for D-044, off unless <c>ForwardedHeaders:LogChain</c> is true: logs the shape of each request's
/// chain of addresses (the connection's peer, every <c>X-Forwarded-For</c> entry, the content delivery network's
/// client headers) before the forwarded headers middleware rewrites them. Addresses are never logged: each one
/// becomes a short tag, keyed with a secret that changes on every start, so the same address gets the same tag
/// within a run and the tags reveal nothing.
/// </summary>
public sealed class ProxyChainLoggingMiddleware(RequestDelegate next, ILogger<ProxyChainLoggingMiddleware> logger)
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Request.Headers;
        var forwardedFor = headers["X-Forwarded-For"].ToString()
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        logger.LogInformation(
            "Proxy chain: peer {Peer}; X-Forwarded-For {Count} entries [{Entries}] (client first); CF-Connecting-IP {CfConnectingIp}; True-Client-IP {TrueClientIp}; X-Real-IP {RealIp}",
            Tag(context.Connection.RemoteIpAddress?.ToString()),
            forwardedFor.Length,
            string.Join(", ", forwardedFor.Select(Tag)),
            Tag(headers["CF-Connecting-IP"].ToString()),
            Tag(headers["True-Client-IP"].ToString()),
            Tag(headers["X-Real-IP"].ToString()));

        return next(context);
    }

    /// <summary>A short tag for an address: the same within a run, and no way back to the address. "-" for none.</summary>
    public static string Tag(string? address) =>
        string.IsNullOrWhiteSpace(address)
            ? "-"
            : Convert.ToHexStringLower(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes(address.Trim())))[..8];
}

/// <summary>Puts the proxy chain diagnostic first in the pipeline, ahead of the forwarded headers middleware.</summary>
public sealed class ProxyChainLoggingStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.UseMiddleware<ProxyChainLoggingMiddleware>();
            next(app);
        };
}
