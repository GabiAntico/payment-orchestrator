using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public interface IPaymentRepository
{
    void Add(Payment payment);

    /// <summary>The merchant's payment, or null if it does not exist or belongs to another merchant.</summary>
    Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken);

    /// <summary>Like <see cref="FindAsync"/>, but tracked: changes to it are saved by the unit of work.</summary>
    Task<Payment?> FindForUpdateAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken);

    /// <summary>
    /// Authorized payments authorized at or before <paramref name="authorizedBefore"/>, oldest first, of
    /// every merchant: for the expiry job, which then changes each one through its merchant.
    /// </summary>
    Task<IReadOnlyList<PaymentReference>> FindAuthorizedBeforeAsync(
        DateTimeOffset authorizedBefore, int limit, CancellationToken cancellationToken);
}

/// <summary>Identifies a payment together with its merchant, so every lookup stays scoped to the merchant.</summary>
public sealed record PaymentReference(Guid MerchantId, Guid PaymentId);
