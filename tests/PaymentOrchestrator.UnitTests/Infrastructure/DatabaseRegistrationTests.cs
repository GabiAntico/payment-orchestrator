using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Infrastructure;
using PaymentOrchestrator.Infrastructure.Persistence;
using PaymentOrchestrator.Infrastructure.Persistence.Postgres;
using PaymentOrchestrator.Infrastructure.Persistence.SqlServer;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Infrastructure;

public class DatabaseRegistrationTests
{
    [Theory]
    [InlineData("SqlServer", typeof(SqlServerDbContext))]
    [InlineData("postgres", typeof(PostgresDbContext))]
    public void Registers_the_context_of_the_configured_provider(string provider, Type expectedContext)
    {
        using var services = BuildServices(provider, "Server=unused");
        using var scope = services.CreateScope();

        scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().ShouldBeOfType(expectedContext);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Oracle")]
    [InlineData("1")]
    public void Rejects_a_missing_or_unknown_provider(string? provider)
    {
        var error = Should.Throw<InvalidOperationException>(() => BuildServices(provider, "Server=unused"));

        error.Message.ShouldContain(DependencyInjection.ProviderKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Rejects_a_missing_connection_string(string? connectionString)
    {
        var error = Should.Throw<InvalidOperationException>(() => BuildServices("SqlServer", connectionString));

        error.Message.ShouldContain(DependencyInjection.ConnectionStringName);
    }

    // Fails when an entity changes without a migration for every provider (D-014).
    [Theory]
    [InlineData(typeof(SqlServerDesignTimeDbContextFactory))]
    [InlineData(typeof(PostgresDesignTimeDbContextFactory))]
    public void Every_provider_has_migrations_for_the_current_model(Type factoryType)
    {
        var factory = (IDesignTimeDbContextFactory<PaymentOrchestratorDbContext>)Activator.CreateInstance(factoryType)!;
        using var context = factory.CreateDbContext([]);

        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    private static ServiceProvider BuildServices(string? provider, string? connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DependencyInjection.ProviderKey] = provider,
                [$"ConnectionStrings:{DependencyInjection.ConnectionStringName}"] = connectionString,
            })
            .Build();

        return new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();
    }
}
