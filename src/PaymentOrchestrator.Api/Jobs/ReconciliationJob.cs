using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Reconciliation;

namespace PaymentOrchestrator.Api.Jobs;

/// <summary>The reconciliation job's settings, in the <c>Reconciliation</c> section (D-034).</summary>
public sealed class ReconciliationOptions : BatchJobOptions
{
    public const string SectionName = "Reconciliation";

    public ReconciliationOptions() => Interval = TimeSpan.FromHours(1);

    /// <summary>How many past days are reconciled if they were not: after an outage, the days missed are caught up.</summary>
    public int LookbackDays { get; set; } = 7;
}

/// <summary>
/// Reconciles each processor's settlement file of every past day not reconciled yet (D-034). A day whose
/// file cannot be read is logged and tried again at the next run.
/// </summary>
public sealed class ReconciliationJob(
    IServiceScopeFactory scopes,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<ReconciliationJob> logger)
    : BatchJob<DueReconciliation, ReconciliationOptions>(scopes, options, timeProvider, logger)
{
    protected override Task<IReadOnlyList<DueReconciliation>> FindAsync(
        IServiceProvider services, DueReconciliation? after, int batchSize, CancellationToken cancellationToken) =>
        services.GetRequiredService<ReconciliationService>().FindDueAsync(after, batchSize, Options.LookbackDays, cancellationToken);

    protected override Task<bool> HandleAsync(IServiceProvider services, DueReconciliation item, CancellationToken cancellationToken) =>
        services.GetRequiredService<ReconciliationService>().ReconcileAsync(item, cancellationToken);

    protected override void LogItemFailed(Exception exception, DueReconciliation item) =>
        Logger.LogError(exception, "Could not reconcile {Processor} for {Day}; it is tried again at the next run.", item.Processor, item.Day);

    protected override void LogRun(int handled, int failed) =>
        Logger.LogInformation("Reconciled {Count} processor days; {Failed} failed.", handled, failed);
}

public static class ReconciliationRegistration
{
    public static IServiceCollection AddReconciliationJob(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddBatchJob<ReconciliationJob, ReconciliationOptions>(configuration, ReconciliationOptions.SectionName);
        services.AddOptions<ReconciliationOptions>()
            .Validate(options => options.LookbackDays is > 0 and <= 90, "Reconciliation needs LookbackDays from 1 to 90.");
        return services;
    }
}
