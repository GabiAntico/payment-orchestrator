using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer;

/// <summary>The model on SQL Server. Its migrations live in <c>Persistence/SqlServer/Migrations</c>.</summary>
public sealed class SqlServerDbContext(DbContextOptions<SqlServerDbContext> options) : PaymentOrchestratorDbContext(options);

/// <summary>
/// Creates the context for the dotnet-ef tool when it adds migrations. Adding a migration never
/// connects to the database, so the connection string is a placeholder.
/// </summary>
public sealed class SqlServerDesignTimeDbContextFactory : IDesignTimeDbContextFactory<SqlServerDbContext>
{
    public SqlServerDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqlServerDbContext>()
            .UseSqlServer("Server=localhost;Database=PaymentOrchestrator")
            .Options);
}
