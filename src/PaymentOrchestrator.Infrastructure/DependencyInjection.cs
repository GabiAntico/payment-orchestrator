using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Application.Metrics;
using PaymentOrchestrator.Application.Overview;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Application.Routing;
using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Infrastructure.Merchants;
using PaymentOrchestrator.Infrastructure.Metrics;
using PaymentOrchestrator.Infrastructure.Overview;
using PaymentOrchestrator.Infrastructure.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;
using PaymentOrchestrator.Infrastructure.Persistence.Postgres;
using PaymentOrchestrator.Infrastructure.Persistence.SqlServer;
using PaymentOrchestrator.Infrastructure.Processors;
using PaymentOrchestrator.Infrastructure.Processors.MercadoPago;
using PaymentOrchestrator.Infrastructure.Reconciliation;
using PaymentOrchestrator.Infrastructure.Routing;
using PaymentOrchestrator.Infrastructure.Webhooks;

namespace PaymentOrchestrator.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "PaymentOrchestrator";
    public const string ProviderKey = "Database:Provider";
    public const string MigrateOnStartupKey = "Database:MigrateOnStartup";
    public const string MercadoPagoAccessTokenKey = "MercadoPago:AccessToken";

    /// <summary>
    /// Applies the pending migrations. EF Core locks the database first, so several instances
    /// starting at the same time do not apply a migration twice.
    /// </summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>();
        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// Registers the infrastructure services. Fails at startup, not on the first request, when the
    /// database configuration is missing or invalid.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Never include the connection string itself in errors: it holds the password.
            throw new InvalidOperationException(
                $"The connection string '{ConnectionStringName}' is not configured (ConnectionStrings:{ConnectionStringName}).");
        }

        // Code depends on PaymentOrchestratorDbContext; the provider decides which subclass backs it.
        switch (ParseProvider(configuration[ProviderKey]))
        {
            case DatabaseProvider.SqlServer:
                services.AddDbContext<PaymentOrchestratorDbContext, SqlServerDbContext>(
                    options => options.UseSqlServer(connectionString));
                break;
            case DatabaseProvider.Postgres:
                services.AddDbContext<PaymentOrchestratorDbContext, PostgresDbContext>(
                    options => options.UseNpgsql(connectionString));
                break;
        }

        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<PaymentOrchestratorDbContext>());
        services.AddScoped<IMerchantRepository, MerchantRepository>();
        services.AddScoped<IPanelUserRepository, PanelUserRepository>();
        services.AddSingleton<IPasswordHasher, PanelPasswordHasher>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IIdempotencyRecordRepository, IdempotencyRecordRepository>();
        services.AddScoped<IMerchantRoutingRepository, MerchantRoutingRepository>();
        services.AddScoped<IWebhookEndpointRepository, WebhookEndpointRepository>();
        services.AddScoped<IWebhookDeliveryRepository, WebhookDeliveryRepository>();
        services.AddSingleton<IWebhookSender, HttpWebhookSender>();
        services.AddScoped<ISettlementFiles, SimulatedSettlementFiles>();
        services.AddScoped<IReconciliationRecords, ReconciliationRecords>();
        services.AddScoped<IProcessorMetricsReader, ProcessorMetricsReader>();
        services.AddScoped<IMerchantOverviewReader, MerchantOverviewReader>();
        services.AddScoped<IReconciliationRunRepository, ReconciliationRunRepository>();
        foreach (var profile in SimulatedProcessors.All)
        {
            services.AddSingleton<IPaymentProcessor>(provider => new SimulatedProcessor(
                profile, provider.GetRequiredService<IServiceScopeFactory>(), provider.GetRequiredService<TimeProvider>()));
        }

        // A real processor, only when it has its credentials: without them nothing here changes (D-058). An empty value is
        // no value, so an optional environment variable can always be passed on.
        if (configuration[MercadoPagoAccessTokenKey]?.Trim() is { Length: > 0 } accessToken)
        {
            services.AddSingleton(_ => new MercadoPagoOrders(accessToken));
            services.AddSingleton<IPaymentProcessor, MercadoPagoProcessor>();
        }

        return services;
    }

    // Exact names only: Enum.TryParse would also accept numbers such as "1".
    private static DatabaseProvider ParseProvider(string? value)
    {
        foreach (var provider in Enum.GetValues<DatabaseProvider>())
        {
            if (string.Equals(value, provider.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return provider;
            }
        }

        throw new InvalidOperationException(
            $"'{ProviderKey}' must be one of: {string.Join(", ", Enum.GetNames<DatabaseProvider>())}.");
    }
}
