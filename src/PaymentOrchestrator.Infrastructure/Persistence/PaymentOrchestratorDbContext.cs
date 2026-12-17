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
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentOrchestratorDbContext).Assembly);

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken)
    {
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
}
