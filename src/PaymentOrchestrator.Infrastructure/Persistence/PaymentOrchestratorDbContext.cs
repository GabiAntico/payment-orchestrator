using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Webhooks;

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
        var added = AddNewPaymentEvents();
        IncrementVersions();
        try
        {
            await SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            Detach(added);
            throw new ConcurrencyConflictException(exception);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception.InnerException))
        {
            Detach(added);
            throw new UniqueConstraintViolationException(exception);
        }
        catch
        {
            Detach(added);
            throw;
        }

        foreach (var payment in ChangeTracker.Entries<Payment>())
        {
            payment.Entity.ClearNewEvents();
        }
    }

    /// <summary>Whether the database rejected a row because its unique key already exists.</summary>
    protected abstract bool IsUniqueConstraintViolation(Exception? exception);

    internal bool IsUniqueConstraintViolation(DbUpdateException exception) => IsUniqueConstraintViolation(exception.InnerException);

    // The transactional outbox (D-028): each status change a payment recorded is inserted in the same
    // transaction as the change itself.
    // Each new event and its webhook delivery are inserted with the change that made it: the outbox (D-028, D-030).
    private List<object> AddNewPaymentEvents()
    {
        var events = ChangeTracker.Entries<Payment>().SelectMany(payment => payment.Entity.NewEvents).ToList();
        var deliveries = events.Select(WebhookDelivery.For).ToList();
        Set<PaymentEvent>().AddRange(events);
        Set<WebhookDelivery>().AddRange(deliveries);
        return [.. events, .. deliveries];
    }

    // Nothing was saved: the events stay new on their payments, and neither they nor their deliveries are
    // left behind to be inserted by a later save on their own.
    private void Detach(List<object> added)
    {
        foreach (var entity in added)
        {
            Entry(entity).State = EntityState.Detached;
        }
    }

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
