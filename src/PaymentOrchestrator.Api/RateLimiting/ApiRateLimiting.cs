using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Api.Authentication;

namespace PaymentOrchestrator.Api.RateLimiting;

/// <summary>Request budgets per fixed window (D-017). Configured in the <c>RateLimiting</c> section.</summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Authenticated calls, counted per merchant.</summary>
    public WindowLimit Merchant { get; set; } = new() { PermitLimit = 100, WindowSeconds = 60 };

    /// <summary>Anonymous calls (registration, missing or invalid keys), counted per client IP address.</summary>
    public WindowLimit Anonymous { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };
}

public sealed class WindowLimit
{
    public int PermitLimit { get; set; }

    public int WindowSeconds { get; set; }

    internal bool IsValid => PermitLimit > 0 && WindowSeconds > 0;
}

public static class ApiRateLimiting
{
    public const string PolicyName = "api";

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .Validate(options => options.Merchant.IsValid && options.Anonymous.IsValid, "Rate limits must be positive.")
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            // An empty 429; the status code pages middleware turns it into problem details.
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };
            options.AddPolicy(PolicyName, Partition);
        });

        return services;
    }

    // Each merchant gets its own budget, so one busy merchant cannot slow down the others.
    // Anonymous calls share a budget per IP address, which also slows down anyone guessing keys.
    // Anonymous endpoints (sign-up, sign-in) count per IP even when a valid key or token comes along:
    // otherwise the keys that open sign-up hands out would buy a password guesser a merchant's budget (D-037).
    private static RateLimitPartition<string> Partition(HttpContext context)
    {
        var limits = context.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitingOptions>>().CurrentValue;
        var anonymousEndpoint = context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null;
        var (key, limit) = context.User.Identity?.IsAuthenticated == true && !anonymousEndpoint
            ? ($"merchant:{context.User.GetMerchantId()}", limits.Merchant)
            : ($"ip:{context.Connection.RemoteIpAddress}", limits.Anonymous);

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit.PermitLimit,
            Window = TimeSpan.FromSeconds(limit.WindowSeconds),
            // Reject at once instead of making callers wait in a queue.
            QueueLimit = 0,
        });
    }
}
