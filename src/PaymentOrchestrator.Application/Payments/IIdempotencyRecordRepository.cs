using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public interface IIdempotencyRecordRepository
{
    void Add(IdempotencyRecord record);

    Task<IdempotencyRecord?> FindAsync(Guid merchantId, string key, CancellationToken cancellationToken);

    /// <summary>Like <see cref="FindAsync"/>, but tracked: changes to it are saved by the unit of work.</summary>
    Task<IdempotencyRecord?> FindForUpdateAsync(Guid merchantId, string key, CancellationToken cancellationToken);
}
