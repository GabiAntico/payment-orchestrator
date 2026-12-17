namespace PaymentOrchestrator.Application.Abstractions;

/// <summary>
/// Saving failed because a row with the same unique key already exists, usually because a
/// concurrent request saved it first. Thrown by <see cref="IUnitOfWork"/> for every database provider.
/// </summary>
public sealed class UniqueConstraintViolationException(Exception innerException)
    : Exception("A row with the same unique key already exists.", innerException);
