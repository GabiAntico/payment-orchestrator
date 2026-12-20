using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Application.Merchants;

/// <summary>Use cases for merchants: registration and authentication.</summary>
public sealed class MerchantService(IMerchantRepository merchants, IUnitOfWork unitOfWork, TimeProvider timeProvider)
{
    public async Task<RegisteredMerchant> RegisterAsync(string name, CancellationToken cancellationToken)
    {
        var registered = Merchant.Register(name, timeProvider.GetUtcNow());

        merchants.Add(registered.Merchant);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return registered;
    }

    public Task<Merchant?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        merchants.FindAsync(id, cancellationToken);

    /// <summary>The merchant that owns the API key, or null if the key is malformed or unknown.</summary>
    public Task<Merchant?> FindByApiKeyAsync(string? apiKey, CancellationToken cancellationToken) =>
        ApiKey.IsWellFormed(apiKey)
            ? merchants.FindByApiKeyHashAsync(ApiKey.Hash(apiKey!), cancellationToken)
            : Task.FromResult<Merchant?>(null);
}
