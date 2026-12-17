using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Domain.Merchants;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Merchants;

internal sealed class MerchantRepository(PaymentOrchestratorDbContext context) : IMerchantRepository
{
    public void Add(Merchant merchant) => context.Set<Merchant>().Add(merchant);

    // Read-only lookups: no change tracking needed.
    public Task<Merchant?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        context.Set<Merchant>().AsNoTracking().FirstOrDefaultAsync(merchant => merchant.Id == id, cancellationToken);

    public Task<Merchant?> FindByApiKeyHashAsync(string apiKeyHash, CancellationToken cancellationToken) =>
        context.Set<Merchant>().AsNoTracking().FirstOrDefaultAsync(merchant => merchant.ApiKeyHash == apiKeyHash, cancellationToken);
}
