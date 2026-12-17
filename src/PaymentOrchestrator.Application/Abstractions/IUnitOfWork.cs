namespace PaymentOrchestrator.Application.Abstractions;

/// <summary>Saves every change made through the repositories in one transaction.</summary>
public interface IUnitOfWork
{
    /// <exception cref="UniqueConstraintViolationException">A row with the same unique key already exists.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
