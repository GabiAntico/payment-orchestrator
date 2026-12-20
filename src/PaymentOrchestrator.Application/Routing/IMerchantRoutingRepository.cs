using PaymentOrchestrator.Domain.Routing;

namespace PaymentOrchestrator.Application.Routing;

public interface IMerchantRoutingRepository
{
    void Add(MerchantRouting routing);

    /// <summary>The merchant's rules, read-only; null when it never set any.</summary>
    Task<MerchantRouting?> FindAsync(Guid merchantId, CancellationToken cancellationToken);

    /// <summary>The merchant's rules, tracked so they can be replaced; null when it never set any.</summary>
    Task<MerchantRouting?> FindForUpdateAsync(Guid merchantId, CancellationToken cancellationToken);
}
