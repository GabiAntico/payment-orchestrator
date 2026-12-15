using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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

        await using var scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>();
        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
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
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await database.DisposeAsync();
    }
}
