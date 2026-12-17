using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Payments;

namespace PaymentOrchestrator.Api.Jobs;

/// <summary>The expiry job's settings, in the <c>AuthorizationExpiry</c> section (D-022).</summary>
public sealed class AuthorizationExpiryOptions
{
    public const string SectionName = "AuthorizationExpiry";

    /// <summary>Off in the integration tests, which run the job themselves.</summary>
    public bool Enabled { get; set; } = true;

    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Payments read per query, so a large backlog never loads at once.</summary>
    public int BatchSize { get; set; } = 100;

    internal bool IsValid => Interval > TimeSpan.Zero && BatchSize is > 0 and <= 1000;
}

/// <summary>
/// Expires the authorizations that were not captured within 7 days (docs/PRODUCT.md). Runs once at
/// startup and then every <see cref="AuthorizationExpiryOptions.Interval"/>. Each payment is expired in
/// its own scope and transaction, so one failure or conflict never blocks the others.
/// </summary>
public sealed class AuthorizationExpiryJob(
    IServiceScopeFactory scopes,
    IOptions<AuthorizationExpiryOptions> options,
    TimeProvider timeProvider,
    ILogger<AuthorizationExpiryJob> logger) : BackgroundService
{
    /// <summary>Expires every authorization due now. Returns how many were expired.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var batchSize = options.Value.BatchSize;
        var expired = 0;
        while (true)
        {
            IReadOnlyList<PaymentReference> due;
            await using (var scope = scopes.CreateAsyncScope())
            {
                due = await scope.ServiceProvider.GetRequiredService<PaymentService>()
                    .FindDueAuthorizationsAsync(batchSize, cancellationToken);
            }

            var expiredInBatch = 0;
            foreach (var payment in due)
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<PaymentService>().ExpireAsync(payment, cancellationToken))
                {
                    expiredInBatch++;
                }
            }

            expired += expiredInBatch;

            // A short batch was the last one. A batch where nothing could be expired would come back
            // the same: stop until the next run instead of looping on it.
            if (due.Count < batchSize || expiredInBatch == 0)
            {
                break;
            }
        }

        if (expired > 0)
        {
            logger.LogInformation("Expired {Count} authorizations that were not captured in time.", expired);
        }

        return expired;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.Interval, timeProvider);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The database may be down for a while: log it and try again at the next tick.
                logger.LogError(exception, "The authorization expiry job failed; it runs again in {Interval}.", options.Value.Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

public static class AuthorizationExpiryRegistration
{
    public static IServiceCollection AddAuthorizationExpiryJob(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AuthorizationExpiryOptions.SectionName);
        services.AddOptions<AuthorizationExpiryOptions>()
            .Bind(section)
            .Validate(options => options.IsValid, "AuthorizationExpiry needs a positive Interval and a BatchSize from 1 to 1000.")
            .ValidateOnStart();

        // Always registered, so it can be run on demand (tests); scheduled only when enabled.
        services.AddSingleton<AuthorizationExpiryJob>();
        if (section.GetValue(nameof(AuthorizationExpiryOptions.Enabled), defaultValue: true))
        {
            services.AddHostedService(provider => provider.GetRequiredService<AuthorizationExpiryJob>());
        }

        return services;
    }
}
