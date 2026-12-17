using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Payments;

namespace PaymentOrchestrator.Api.Jobs;

/// <summary>The resolution job's settings, in the <c>UnknownPaymentResolution</c> section (D-027).</summary>
public sealed class UnknownPaymentResolutionOptions
{
    public const string SectionName = "UnknownPaymentResolution";

    /// <summary>Off in the integration tests, which run the job themselves.</summary>
    public bool Enabled { get; set; } = true;

    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Payments read per query, so a large backlog never loads at once.</summary>
    public int BatchSize { get; set; } = 100;

    internal bool IsValid => Interval > TimeSpan.Zero && BatchSize is > 0 and <= 1000;
}

/// <summary>
/// Asks the processors about the payments left <c>Unknown</c> (a timeout, a crash) and settles the ones they
/// can tell about (D-027). Runs once at startup and then every <see cref="UnknownPaymentResolutionOptions.Interval"/>.
/// Each payment is resolved in its own scope and transaction, so one failure never blocks the others.
/// </summary>
public sealed class UnknownPaymentResolutionJob(
    IServiceScopeFactory scopes,
    IOptions<UnknownPaymentResolutionOptions> options,
    TimeProvider timeProvider,
    ILogger<UnknownPaymentResolutionJob> logger) : BackgroundService
{
    /// <summary>
    /// Asks about every Unknown payment due now. Returns how many were resolved. A payment that fails is
    /// logged and left for the next run; the others go on.
    /// </summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var batchSize = options.Value.BatchSize;
        var resolved = 0;
        var failed = 0;
        UnknownPayment? last = null;
        while (true)
        {
            IReadOnlyList<UnknownPayment> unknown;
            await using (var scope = scopes.CreateAsyncScope())
            {
                unknown = await scope.ServiceProvider.GetRequiredService<PaymentService>()
                    .FindUnknownPaymentsAsync(last, batchSize, cancellationToken);
            }

            foreach (var payment in unknown)
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var resolution = await scope.ServiceProvider.GetRequiredService<PaymentService>()
                        .ResolveUnknownAsync(payment, cancellationToken);
                    if (resolution is UnknownResolution.Authorized or UnknownResolution.Declined or UnknownResolution.Failed)
                    {
                        resolved++;
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failed++;
                    logger.LogError(exception, "Could not resolve payment {PaymentId}; it is retried at the next run.", payment.PaymentId);
                }
            }

            // Each page starts after the last payment read, so it always moves forward. A short page was the last.
            if (unknown.Count < batchSize)
            {
                break;
            }

            last = unknown[^1];
        }

        if (resolved > 0 || failed > 0)
        {
            logger.LogInformation("Resolved {Count} Unknown payments; {Failed} failed.", resolved, failed);
        }

        return resolved;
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
                logger.LogError(exception, "The Unknown payment resolution job failed; it runs again in {Interval}.", options.Value.Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

public static class UnknownPaymentResolutionRegistration
{
    public static IServiceCollection AddUnknownPaymentResolutionJob(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(UnknownPaymentResolutionOptions.SectionName);
        services.AddOptions<UnknownPaymentResolutionOptions>()
            .Bind(section)
            .Validate(options => options.IsValid, "UnknownPaymentResolution needs a positive Interval and a BatchSize from 1 to 1000.")
            .ValidateOnStart();

        // Always registered, so it can be run on demand (tests); scheduled only when enabled.
        services.AddSingleton<UnknownPaymentResolutionJob>();
        if (section.GetValue(nameof(UnknownPaymentResolutionOptions.Enabled), defaultValue: true))
        {
            services.AddHostedService(provider => provider.GetRequiredService<UnknownPaymentResolutionJob>());
        }

        return services;
    }
}
