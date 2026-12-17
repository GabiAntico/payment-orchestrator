using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public interface IIdempotencyRecordRepository
{
    void Add(IdempotencyRecord record);

    Task<IdempotencyRecord?> FindAsync(Guid merchantId, string key, CancellationToken cancellationToken);
}
