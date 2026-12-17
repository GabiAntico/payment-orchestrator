using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Payments;

internal sealed class IdempotencyRecordRepository(PaymentOrchestratorDbContext context) : IIdempotencyRecordRepository
{
    public void Add(IdempotencyRecord record) => context.Set<IdempotencyRecord>().Add(record);

    public Task<IdempotencyRecord?> FindAsync(Guid merchantId, string key, CancellationToken cancellationToken) =>
        context.Set<IdempotencyRecord>().AsNoTracking()
            .FirstOrDefaultAsync(record => record.MerchantId == merchantId && record.Key == key, cancellationToken);
}
