using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Abstractions;

namespace PaymentOrchestrator.Infrastructure.Persistence;

/// <summary>
/// The application's EF Core model, shared by every database provider. Each provider has its own
/// subclass only so that it keeps its own migrations (D-014); the rest of the code depends on this type.
/// </summary>
public abstract class PaymentOrchestratorDbContext(DbContextOptions options) : DbContext(options), IUnitOfWork
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentOrchestratorDbContext).Assembly);

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken) =>
        await SaveChangesAsync(cancellationToken);
}
