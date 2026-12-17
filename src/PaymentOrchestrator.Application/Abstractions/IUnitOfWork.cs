namespace PaymentOrchestrator.Application.Abstractions;

/// <summary>Saves every change made through the repositories in one transaction.</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
