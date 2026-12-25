using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>
/// A payment processor: the simulated ones (docs/PRODUCT.md) and, with its credentials, Mercado Pago (D-058).
/// <see cref="ProcessorRouter"/> chooses among them.
/// </summary>
public interface IPaymentProcessor
{
    /// <summary>Its name, currencies and fees: what routing decides with.</summary>
    ProcessorProfile Profile { get; }

    Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken);

    /// <summary>Collects the whole authorized amount. True only when the processor confirmed it.</summary>
    Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken);

    /// <summary>Releases the authorized amount without collecting it. True only when the processor confirmed it.</summary>
    Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken);

    /// <summary>Returns part or all of the captured amount. True only when the processor confirmed it.</summary>
    Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// What the processor did with an authorization: to resolve a payment left
    /// <c>Unknown</c> after a timeout or a crash (D-027). A failure or no answer means it cannot tell yet.
    /// </summary>
    Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken);
}

/// <param name="AttemptId">
/// The authorization's idempotency key: the processor treats every request with the same id as one, so
/// a repeated request can never charge twice. Later operations refer to the authorization by this id.
/// </param>
public sealed record AuthorizationRequest(Guid AttemptId, Money Amount, string PaymentMethodToken);

/// <param name="AuthorizationId">
/// The authorization at the processor: the id of the attempt it approved (<c>Payment.ProcessorReference</c>).
/// Repeating a capture or a void of the same authorization is safe: the processor does it once.
/// </param>
/// <param name="ProcessorPaymentId">The processor's own id for the payment, if it gave one (D-057).</param>
public sealed record PaymentOperationRequest(Guid AuthorizationId, Money Amount, string? ProcessorPaymentId = null);

/// <param name="IdempotencyKey">
/// The merchant's key for this refund. The processor does each refund of a payment once per key, so a
/// retry with the same key never refunds twice.
/// </param>
/// <param name="RefundedInTotal">
/// Everything refunded from the payment once this refund is done, this one included: a processor that cannot repeat its
/// answer to a key can still tell whether the refund was done.
/// </param>
/// <param name="ProcessorPaymentId">The processor's own id for the payment, if it gave one (D-057).</param>
public sealed record RefundRequest(
    Guid AuthorizationId, string IdempotencyKey, Money Amount, Money RefundedInTotal, string? ProcessorPaymentId = null);

/// <param name="AuthorizationId">The id the authorization was requested with: <see cref="AuthorizationRequest.AttemptId"/>.</param>
/// <param name="ProcessorPaymentId">The processor's own id for the payment; null when its answer was lost.</param>
/// <param name="RequestedAt">When it was requested, for a processor that searches by date.</param>
public sealed record AuthorizationQuery(Guid AuthorizationId, string? ProcessorPaymentId, DateTimeOffset RequestedAt);

/// <param name="Reason">Why the payment was declined, as reported by the processor.</param>
/// <param name="ProcessorPaymentId">
/// The processor's own id for the payment, if it gives one, whatever the outcome (D-057): 1 to 64 visible ASCII
/// characters.
/// </param>
public sealed record AuthorizationResult(AuthorizationOutcome Outcome, string? Reason = null, string? ProcessorPaymentId = null);

public enum AuthorizationOutcome
{
    /// <summary>The issuer approved the payment: the funds are held.</summary>
    Approved = 1,

    /// <summary>The issuer refused it (insufficient funds, card blocked…). Not an outage.</summary>
    Declined,

    /// <summary>The processor refused the request before processing it: nothing was charged.</summary>
    Unavailable,

    /// <summary>No answer in time: the processor may or may not have charged the customer.</summary>
    Timeout,
}

/// <param name="Reason">Why the issuer declined it, when <see cref="Status"/> is Declined.</param>
/// <param name="ProcessorPaymentId">The processor's own id for the payment, if it gives one (D-057).</param>
public sealed record AuthorizationStatusResult(AuthorizationStatus Status, string? Reason = null, string? ProcessorPaymentId = null);

/// <summary>What the processor says it did with an authorization request.</summary>
public enum AuthorizationStatus
{
    /// <summary>It authorized the payment: the funds are held.</summary>
    Approved = 1,

    /// <summary>The issuer refused it.</summary>
    Declined,

    /// <summary>It never processed a request with this id: nothing was charged.</summary>
    NotFound,

    /// <summary>It is still processing it: ask again later.</summary>
    Pending,
}
