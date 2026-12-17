using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Application.Merchants;

public interface IMerchantRepository
{
    void Add(Merchant merchant);

    Task<Merchant?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<Merchant?> FindByApiKeyHashAsync(string apiKeyHash, CancellationToken cancellationToken);
}
