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
    /// Authorized payments authorized at or before <paramref name="authorizedBefore"/>, of every merchant,
    /// ordered by authorization time and id: for the expiry job, which then changes each one through its
    /// merchant. Pass the last one read as <paramref name="after"/> to read the next page.
    /// </summary>
    Task<IReadOnlyList<DueAuthorization>> FindAuthorizedBeforeAsync(
        DateTimeOffset authorizedBefore, DueAuthorization? after, int limit, CancellationToken cancellationToken);
}

/// <summary>
/// An Authorized payment due to expire, with its merchant so every lookup stays scoped to the merchant,
/// and its authorization time to page through them.
/// </summary>
public sealed record DueAuthorization(Guid MerchantId, Guid PaymentId, DateTimeOffset AuthorizedAt);
