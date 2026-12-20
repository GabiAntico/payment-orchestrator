using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Payments;

namespace PaymentOrchestrator.Api.Jobs;

/// <summary>The expiry job's settings, in the <c>AuthorizationExpiry</c> section (D-022).</summary>
public sealed class AuthorizationExpiryOptions : BatchJobOptions
{
    public const string SectionName = "AuthorizationExpiry";

    public AuthorizationExpiryOptions() => Interval = TimeSpan.FromMinutes(15);
}

/// <summary>Expires the authorizations that were not captured within 7 days (docs/PRODUCT.md).</summary>
public sealed class AuthorizationExpiryJob(
    IServiceScopeFactory scopes,
    IOptions<AuthorizationExpiryOptions> options,
    TimeProvider timeProvider,
    ILogger<AuthorizationExpiryJob> logger)
    : BatchJob<DueAuthorization, AuthorizationExpiryOptions>(scopes, options, timeProvider, logger)
{
    protected override Task<IReadOnlyList<DueAuthorization>> FindAsync(
        IServiceProvider services, DueAuthorization? after, int batchSize, CancellationToken cancellationToken) =>
        services.GetRequiredService<PaymentService>().FindDueAuthorizationsAsync(after, batchSize, cancellationToken);

    protected override Task<bool> HandleAsync(IServiceProvider services, DueAuthorization item, CancellationToken cancellationToken) =>
        services.GetRequiredService<PaymentService>().ExpireAsync(item, cancellationToken);

    protected override void LogItemFailed(Exception exception, DueAuthorization item) =>
        Logger.LogError(exception, "Could not expire payment {PaymentId}; it is retried at the next run.", item.PaymentId);

    protected override void LogRun(int handled, int failed) =>
        Logger.LogInformation("Expired {Count} authorizations that were not captured in time; {Failed} failed.", handled, failed);
}

public static class AuthorizationExpiryRegistration
{
    public static IServiceCollection AddAuthorizationExpiryJob(this IServiceCollection services, IConfiguration configuration) =>
        services.AddBatchJob<AuthorizationExpiryJob, AuthorizationExpiryOptions>(configuration, AuthorizationExpiryOptions.SectionName);
}
