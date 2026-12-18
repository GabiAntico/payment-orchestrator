using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Webhooks;

namespace PaymentOrchestrator.Api.Jobs;

/// <summary>The delivery job's settings, in the <c>WebhookDelivery</c> section (D-030).</summary>
public sealed class WebhookDeliveryOptions : BatchJobOptions
{
    public const string SectionName = "WebhookDelivery";

    /// <summary>Also the delay of a first attempt: a new event waits at most this long.</summary>
    public WebhookDeliveryOptions() => Interval = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Sends the payment events to the merchants' webhook endpoints, and retries the failed ones when they
/// are due (D-030). Several deliveries go out at once, so a slow endpoint does not hold up the others.
/// </summary>
public sealed class WebhookDeliveryJob(
    IServiceScopeFactory scopes,
    IOptions<WebhookDeliveryOptions> options,
    TimeProvider timeProvider,
    ILogger<WebhookDeliveryJob> logger)
    : BatchJob<DueWebhookDelivery, WebhookDeliveryOptions>(scopes, options, timeProvider, logger)
{
    protected override int MaxParallelism => 8;

    protected override Task<IReadOnlyList<DueWebhookDelivery>> FindAsync(
        IServiceProvider services, DueWebhookDelivery? after, int batchSize, CancellationToken cancellationToken) =>
        services.GetRequiredService<WebhookDeliveryService>().FindDueAsync(after, batchSize, cancellationToken);

    protected override async Task<bool> HandleAsync(IServiceProvider services, DueWebhookDelivery item, CancellationToken cancellationToken) =>
        await services.GetRequiredService<WebhookDeliveryService>().DeliverAsync(item, cancellationToken) is not WebhookDeliveryOutcome.NotDue;

    protected override void LogItemFailed(Exception exception, DueWebhookDelivery item) =>
        Logger.LogError(exception, "Could not deliver webhook {DeliveryId}; it is retried when its lease ends.", item.Id);

    protected override void LogRun(int handled, int failed) =>
        Logger.LogInformation("Made {Count} webhook delivery attempts; {Failed} could not be recorded.", handled, failed);
}

public static class WebhookDeliveryRegistration
{
    public static IServiceCollection AddWebhookDeliveryJob(this IServiceCollection services, IConfiguration configuration) =>
        services.AddBatchJob<WebhookDeliveryJob, WebhookDeliveryOptions>(configuration, WebhookDeliveryOptions.SectionName);
}
