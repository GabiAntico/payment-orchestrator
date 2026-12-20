using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Routing;
using PaymentOrchestrator.Domain.Routing;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Routing;

internal sealed class MerchantRoutingRepository(PaymentOrchestratorDbContext context) : IMerchantRoutingRepository
{
    public void Add(MerchantRouting routing) => context.Set<MerchantRouting>().Add(routing);

    public Task<MerchantRouting?> FindAsync(Guid merchantId, CancellationToken cancellationToken) =>
        context.Set<MerchantRouting>().AsNoTracking().FirstOrDefaultAsync(routing => routing.MerchantId == merchantId, cancellationToken);

    public Task<MerchantRouting?> FindForUpdateAsync(Guid merchantId, CancellationToken cancellationToken) =>
        context.Set<MerchantRouting>().FirstOrDefaultAsync(routing => routing.MerchantId == merchantId, cancellationToken);
}
