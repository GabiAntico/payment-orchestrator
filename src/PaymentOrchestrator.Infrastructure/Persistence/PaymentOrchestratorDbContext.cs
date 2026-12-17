using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Abstractions;

namespace PaymentOrchestrator.Infrastructure.Persistence;

/// <summary>
/// The application's EF Core model, shared by every database provider. Each provider has its own
/// subclass so that it keeps its own migrations (D-014) and its own error codes; the rest of the
/// code depends on this type.
/// </summary>
public abstract class PaymentOrchestratorDbContext(DbContextOptions options) : DbContext(options), IUnitOfWork
{
    /// <summary>
    /// A shadow property, a concurrency token, of entities that several requests may change at once
    /// (D-020). Every save of a changed row increments it and requires the value that was read.
    /// </summary>
    internal const string VersionProperty = "Version";

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentOrchestratorDbContext).Assembly);

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken)
    {
        IncrementVersions();
        try
        {
            await SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException(exception);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception.InnerException))
        {
            throw new UniqueConstraintViolationException(exception);
        }
    }

    /// <summary>Whether the database rejected a row because its unique key already exists.</summary>
    protected abstract bool IsUniqueConstraintViolation(Exception? exception);

    // The UPDATE then says "WHERE Version = <the value read>": if another request saved the row
    // first, no row matches and EF Core reports a concurrency conflict.
    private void IncrementVersions()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Modified && entry.Metadata.FindProperty(VersionProperty) is not null)
            {
                var version = entry.Property(VersionProperty);
                version.CurrentValue = (int)version.OriginalValue! + 1;
            }
        }
    }
}
