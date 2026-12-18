using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Payments;

namespace PaymentOrchestrator.Api.Jobs;

/// <summary>The resolution job's settings, in the <c>UnknownPaymentResolution</c> section (D-027).</summary>
public sealed class UnknownPaymentResolutionOptions : BatchJobOptions
{
    public const string SectionName = "UnknownPaymentResolution";

    public UnknownPaymentResolutionOptions() => Interval = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Asks the processors about the payments left <c>Unknown</c> (a timeout, a crash) and settles the ones they
/// can tell about (D-027).
/// </summary>
public sealed class UnknownPaymentResolutionJob(
    IServiceScopeFactory scopes,
    IOptions<UnknownPaymentResolutionOptions> options,
    TimeProvider timeProvider,
    ILogger<UnknownPaymentResolutionJob> logger)
    : BatchJob<UnknownPayment, UnknownPaymentResolutionOptions>(scopes, options, timeProvider, logger)
{
    protected override Task<IReadOnlyList<UnknownPayment>> FindAsync(
        IServiceProvider services, UnknownPayment? after, int batchSize, CancellationToken cancellationToken) =>
        services.GetRequiredService<PaymentService>().FindUnknownPaymentsAsync(after, batchSize, cancellationToken);

    protected override async Task<bool> HandleAsync(IServiceProvider services, UnknownPayment item, CancellationToken cancellationToken) =>
        await services.GetRequiredService<PaymentService>().ResolveUnknownAsync(item, cancellationToken)
            is UnknownResolution.Authorized or UnknownResolution.Declined or UnknownResolution.Failed;

    protected override void LogItemFailed(Exception exception, UnknownPayment item) =>
        Logger.LogError(exception, "Could not resolve payment {PaymentId}; it is retried at the next run.", item.PaymentId);

    protected override void LogRun(int handled, int failed) =>
        Logger.LogInformation("Resolved {Count} Unknown payments; {Failed} failed.", handled, failed);
}

public static class UnknownPaymentResolutionRegistration
{
    public static IServiceCollection AddUnknownPaymentResolutionJob(this IServiceCollection services, IConfiguration configuration) =>
        services.AddBatchJob<UnknownPaymentResolutionJob, UnknownPaymentResolutionOptions>(configuration, UnknownPaymentResolutionOptions.SectionName);
}
