using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace PaymentOrchestrator.Infrastructure.Persistence.Postgres;

/// <summary>The model on PostgreSQL. Its migrations live in <c>Persistence/Postgres/Migrations</c>.</summary>
public sealed class PostgresDbContext(DbContextOptions<PostgresDbContext> options) : PaymentOrchestratorDbContext(options)
{
    protected override bool IsUniqueConstraintViolation(Exception? exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

/// <summary>
/// Creates the context for the dotnet-ef tool when it adds migrations. Adding a migration never
/// connects to the database, so the connection string is a placeholder.
/// </summary>
public sealed class PostgresDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PostgresDbContext>
{
    public PostgresDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PostgresDbContext>()
            .UseNpgsql("Host=localhost;Database=payment_orchestrator")
            .Options);
}
