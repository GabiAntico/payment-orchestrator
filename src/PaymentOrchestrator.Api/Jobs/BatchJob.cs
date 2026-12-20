using Microsoft.Extensions.Options;

namespace PaymentOrchestrator.Api.Jobs;

/// <summary>The settings every batch job shares; each job binds them from its own section.</summary>
public abstract class BatchJobOptions
{
    /// <summary>Off in the integration tests, which run the job themselves.</summary>
    public bool Enabled { get; set; } = true;

    public TimeSpan Interval { get; set; }

    /// <summary>Items read per query, so a large backlog never loads at once.</summary>
    public int BatchSize { get; set; } = 100;

    internal bool IsValid => Interval > TimeSpan.Zero && BatchSize is > 0 and <= 1000;
}

/// <summary>
/// A job that runs once at startup and then every <see cref="BatchJobOptions.Interval"/>, and works through
/// the items due, a page at a time. Each item is handled in its own scope and transaction, so one failure
/// never blocks the others: it is logged and the item is left for the next run.
/// </summary>
/// <typeparam name="TItem">What a page holds; the last item of a page is where the next page starts.</typeparam>
public abstract class BatchJob<TItem, TOptions> : BackgroundService
    where TItem : class
    where TOptions : BatchJobOptions
{
    private readonly IServiceScopeFactory scopes;
    private readonly TimeProvider timeProvider;

    protected BatchJob(IServiceScopeFactory scopes, IOptions<TOptions> options, TimeProvider timeProvider, ILogger logger)
    {
        this.scopes = scopes;
        this.timeProvider = timeProvider;
        Options = options.Value;
        Logger = logger;
    }

    protected TOptions Options { get; }

    protected ILogger Logger { get; }

    /// <summary>
    /// How many items of a page are handled at once. 1 by default: one after another. A job whose items
    /// wait on the network raises it, so one slow item does not hold up the rest.
    /// </summary>
    protected virtual int MaxParallelism => 1;

    /// <summary>
    /// Handles every item due now. Returns how many changed something (<see cref="HandleAsync"/> returned
    /// true). An item that fails is logged and left for the next run; the others go on.
    /// </summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var batchSize = Options.BatchSize;
        var handled = 0;
        var failed = 0;
        TItem? last = null;
        while (true)
        {
            IReadOnlyList<TItem> page;
            await using (var scope = scopes.CreateAsyncScope())
            {
                page = await FindAsync(scope.ServiceProvider, last, batchSize, cancellationToken);
            }

            var parallel = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism, CancellationToken = cancellationToken };
            await Parallel.ForEachAsync(page, parallel, async (item, itemCancellationToken) =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    if (await HandleAsync(scope.ServiceProvider, item, itemCancellationToken))
                    {
                        Interlocked.Increment(ref handled);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    Interlocked.Increment(ref failed);
                    LogItemFailed(exception, item);
                }
            });

            // Each page starts after the last item read, so it always moves forward. A short page was the last.
            if (page.Count < batchSize)
            {
                break;
            }

            last = page[^1];
        }

        if (handled > 0 || failed > 0)
        {
            LogRun(handled, failed);
        }

        return handled;
    }

    /// <summary>The next page of items due, after <paramref name="after"/> (null for the first page).</summary>
    protected abstract Task<IReadOnlyList<TItem>> FindAsync(
        IServiceProvider services, TItem? after, int batchSize, CancellationToken cancellationToken);

    /// <summary>Handles one item in its own scope. True when it changed something.</summary>
    protected abstract Task<bool> HandleAsync(IServiceProvider services, TItem item, CancellationToken cancellationToken);

    /// <summary>Logs an item that failed; it is retried at the next run.</summary>
    protected abstract void LogItemFailed(Exception exception, TItem item);

    /// <summary>Logs what a run did, when it did anything.</summary>
    protected abstract void LogRun(int handled, int failed);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Options.Interval, timeProvider);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The database may be down for a while: log it and try again at the next tick.
                Logger.LogError(exception, "The job {Job} failed; it runs again in {Interval}.", GetType().Name, Options.Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

internal static class BatchJobRegistration
{
    /// <summary>
    /// Binds and validates the job's settings. The job is always registered, so it can be run on demand
    /// (tests), and scheduled only when enabled.
    /// </summary>
    public static IServiceCollection AddBatchJob<TJob, TOptions>(
        this IServiceCollection services, IConfiguration configuration, string sectionName)
        where TJob : class, IHostedService
        where TOptions : BatchJobOptions
    {
        var section = configuration.GetSection(sectionName);
        services.AddOptions<TOptions>()
            .Bind(section)
            .Validate(options => options.IsValid, $"{sectionName} needs a positive Interval and a BatchSize from 1 to 1000.")
            .ValidateOnStart();

        services.AddSingleton<TJob>();
        if (section.GetValue(nameof(BatchJobOptions.Enabled), defaultValue: true))
        {
            services.AddHostedService(provider => provider.GetRequiredService<TJob>());
        }

        return services;
    }
}
