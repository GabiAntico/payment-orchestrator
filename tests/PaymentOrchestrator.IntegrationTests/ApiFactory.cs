using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using PaymentOrchestrator.Infrastructure;
using PaymentOrchestrator.Infrastructure.Persistence;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(PaymentOrchestrator.IntegrationTests.ApiFactory))]

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>
/// The real API host, backed by a real SQL Server in a container (D-014). One instance, and so one
/// container, is shared by every test in the assembly; the schema is created by the migrations,
/// as in a deployment.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Same engine as the development database.
    private const string SqlServerImage = "mcr.microsoft.com/mssql/server:2025-latest";

    private readonly MsSqlContainer database = new MsSqlBuilder(SqlServerImage).Build();

    public async ValueTask InitializeAsync()
    {
        await database.StartAsync(TestContext.Current.CancellationToken);

        // Starts the host now, so the migrations run once here and not inside the first test.
        _ = Services;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The container's connection string points to "master": use a database of our own.
        var connectionString = new SqlConnectionStringBuilder(database.GetConnectionString())
        {
            InitialCatalog = "PaymentOrchestrator",
        }.ConnectionString;

        builder.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
        builder.UseSetting(DependencyInjection.ProviderKey, nameof(DatabaseProvider.SqlServer));
        builder.UseSetting(DependencyInjection.MigrateOnStartupKey, "true");

        // Every test calls from the same (empty) client address: keep the anonymous budget out of the
        // way. RateLimitingTests sets its own limits.
        builder.UseSetting("RateLimiting:Anonymous:PermitLimit", "10000");
        builder.UseSetting("RateLimiting:Merchant:PermitLimit", "10000");

        // The jobs look at every merchant's payments: their tests run them on demand.
        builder.UseSetting("AuthorizationExpiry:Enabled", "false");
        builder.UseSetting("UnknownPaymentResolution:Enabled", "false");
        builder.UseSetting("WebhookDelivery:Enabled", "false");
        builder.UseSetting("Reconciliation:Enabled", "false");

        // One shared circuit per processor would let a test's failures skip processors in another test:
        // CircuitBreakerTests turns it on in an API of its own.
        builder.UseSetting("CircuitBreaker:Enabled", "false");

        // The tests run as Development, which allows local webhook receivers: they check the deployed rules.
        builder.UseSetting("Webhooks:AllowHttp", "false");
        builder.UseSetting("Webhooks:AllowPrivateNetworks", "false");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await database.DisposeAsync();
    }
}
