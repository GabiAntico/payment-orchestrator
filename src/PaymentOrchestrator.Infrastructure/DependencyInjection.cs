using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Infrastructure.Persistence;
using PaymentOrchestrator.Infrastructure.Persistence.Postgres;
using PaymentOrchestrator.Infrastructure.Persistence.SqlServer;

namespace PaymentOrchestrator.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "PaymentOrchestrator";
    public const string ProviderKey = "Database:Provider";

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
