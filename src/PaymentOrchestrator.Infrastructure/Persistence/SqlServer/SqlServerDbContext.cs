using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer;

/// <summary>The model on SQL Server. Its migrations live in <c>Persistence/SqlServer/Migrations</c>.</summary>
public sealed class SqlServerDbContext(DbContextOptions<SqlServerDbContext> options) : PaymentOrchestratorDbContext(options)
{
    // 2627: unique constraint (a primary key, for example); 2601: unique index.
    private const int UniqueConstraintError = 2627;
    private const int UniqueIndexError = 2601;

    // Binary: text matches only character for character.
    private const string ExactCollation = "Latin1_General_100_BIN2";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // SQL Server compares text ignoring case by default; PostgreSQL does not. Idempotency keys and payment
        // references are compared exactly on both, so "abc" and "ABC" are different everywhere.
        modelBuilder.Entity<IdempotencyRecord>().Property(record => record.Key).UseCollation(ExactCollation);
        modelBuilder.Entity<Payment>().Property(payment => payment.Reference).UseCollation(ExactCollation);
        modelBuilder.Entity<PaymentEvent>().Property(paymentEvent => paymentEvent.Reference).UseCollation(ExactCollation);
    }

    protected override bool IsUniqueConstraintViolation(Exception? exception) =>
        exception is SqlException { Number: UniqueConstraintError or UniqueIndexError };
}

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
