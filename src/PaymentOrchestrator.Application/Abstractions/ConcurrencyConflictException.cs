namespace PaymentOrchestrator.Application.Abstractions;

/// <summary>
/// Saving failed because another request changed the same row after it was read (optimistic
/// concurrency). Nothing of the failed save is stored.
/// </summary>
public sealed class ConcurrencyConflictException(Exception innerException)
    : Exception("The data was changed by another request after it was read.", innerException);
