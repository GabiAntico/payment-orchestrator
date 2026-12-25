using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaymentOrchestrator.Infrastructure;
using PaymentOrchestrator.Infrastructure.Persistence;
using PaymentOrchestrator.Infrastructure.Persistence.Postgres;
using PaymentOrchestrator.Infrastructure.Persistence.SqlServer;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PaymentOrchestrator.IntegrationTests.ApiFactory))]

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>
/// The real API host, backed by a real database in a container (D-014): SQL Server, the development engine, or
/// PostgreSQL, the deployed one, when <c>TEST_DATABASE_PROVIDER</c> is <c>Postgres</c> (D-045). One instance,
/// and so one container, is shared by every test in the assembly; the schema is created by the migrations, as
/// in a deployment.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>The environment variable that picks the database engine the tests run on.</summary>
    public const string ProviderVariable = "TEST_DATABASE_PROVIDER";

    // Same engines as the development database and the deployed one.
    private const string SqlServerImage = "mcr.microsoft.com/mssql/server:2025-latest";
    private const string PostgresImage = "postgres:17";

    private const string DatabaseName = "PaymentOrchestrator";

    private readonly IDatabaseContainer database = Provider switch
    {
        DatabaseProvider.Postgres => new PostgreSqlBuilder(PostgresImage).Build(),
        _ => new MsSqlBuilder(SqlServerImage).Build(),
    };

    /// <summary>The engine the tests run on.</summary>
    public static DatabaseProvider Provider { get; } = ProviderNamed(Environment.GetEnvironmentVariable(ProviderVariable));

    // SQL Server when the variable is not set. A value that names no engine stops the tests: falling back to
    // SQL Server would let a PostgreSQL run pass without touching PostgreSQL.
    private static DatabaseProvider ProviderNamed(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return DatabaseProvider.SqlServer;
        }

        foreach (var provider in Enum.GetValues<DatabaseProvider>())
        {
            if (string.Equals(provider.ToString(), name, StringComparison.OrdinalIgnoreCase))
            {
                return provider;
            }
        }

        throw new InvalidOperationException(
            $"{ProviderVariable} is '{name}'; it must be one of: {string.Join(", ", Enum.GetNames<DatabaseProvider>())}.");
    }

    public async ValueTask InitializeAsync()
    {
        await database.StartAsync(TestContext.Current.CancellationToken);

        // Starts the host now, so the migrations run once here and not inside the first test.
        _ = Services;
    }

    /// <summary>A database of the test's own on the same server, not created yet: for the tests of the migrations.</summary>
    public PaymentOrchestratorDbContext NewDatabase() =>
        Provider == DatabaseProvider.Postgres
            ? new PostgresDbContext(new DbContextOptionsBuilder<PostgresDbContext>().UseNpgsql(ConnectionStringOf(NewName())).Options)
            : new SqlServerDbContext(new DbContextOptionsBuilder<SqlServerDbContext>().UseSqlServer(ConnectionStringOf(NewName())).Options);

    private static string NewName() => $"Test{Guid.CreateVersion7():N}";

    // The container's connection string points to the engine's default database.
    private string ConnectionStringOf(string databaseName) =>
        Provider == DatabaseProvider.Postgres
            ? new NpgsqlConnectionStringBuilder(database.GetConnectionString()) { Database = databaseName }.ConnectionString
            : new SqlConnectionStringBuilder(database.GetConnectionString()) { InitialCatalog = databaseName }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", ConnectionStringOf(DatabaseName));
        builder.UseSetting(DependencyInjection.ProviderKey, Provider.ToString());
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
