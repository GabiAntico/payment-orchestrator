using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public interface IPaymentRepository
{
    void Add(Payment payment);

    /// <summary>The merchant's payment, or null if it does not exist or belongs to another merchant.</summary>
    Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken);

    /// <summary>
    /// The status changes of the merchant's payment, oldest first; null if the payment does not exist or
    /// belongs to another merchant (D-028).
    /// </summary>
    Task<IReadOnlyList<PaymentEvent>?> FindEventsAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken);

    /// <summary>
    /// The merchant's payments that match the filter, newest first (creation time, then id). Pass the id of the
    /// last one read as <paramref name="after"/> to read the next page; an id that is not one of the merchant's
    /// payments gives an empty page.
    /// </summary>
    Task<IReadOnlyList<PaymentSummary>> ListAsync(
        Guid merchantId, PaymentFilter filter, Guid? after, int limit, CancellationToken cancellationToken);

    /// <summary>Like <see cref="FindAsync"/>, but tracked: changes to it are saved by the unit of work.</summary>
    Task<Payment?> FindForUpdateAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken);

    /// <summary>
    /// Authorized payments authorized at or before <paramref name="authorizedBefore"/>, of every merchant,
    /// ordered by authorization time and id: for the expiry job, which then changes each one through its
    /// merchant. Pass the last one read as <paramref name="after"/> to read the next page.
    /// </summary>
    Task<IReadOnlyList<DueAuthorization>> FindAuthorizedBeforeAsync(
        DateTimeOffset authorizedBefore, DueAuthorization? after, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Unknown payments, of every merchant, last changed at or before <paramref name="changedBefore"/>, ordered
    /// by that time and id: for the resolution job (D-027). Pass the last one read as <paramref name="after"/>.
    /// </summary>
    Task<IReadOnlyList<UnknownPayment>> FindUnknownChangedBeforeAsync(
        DateTimeOffset changedBefore, UnknownPayment? after, int limit, CancellationToken cancellationToken);
}

/// <summary>
/// An Authorized payment due to expire, with its merchant so every lookup stays scoped to the merchant,
/// and its authorization time to page through them.
/// </summary>
public sealed record DueAuthorization(Guid MerchantId, Guid PaymentId, DateTimeOffset AuthorizedAt);

/// <summary>An Unknown payment to resolve, with its merchant and its last change time to page through them.</summary>
public sealed record UnknownPayment(Guid MerchantId, Guid PaymentId, DateTimeOffset UpdatedAt);
