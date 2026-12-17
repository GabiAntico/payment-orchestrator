using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>
/// A payment processor. The ones in this project are simulated (docs/PRODUCT.md); there are several,
/// and <see cref="ProcessorRouter"/> chooses among them.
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
public sealed record PaymentOperationRequest(Guid AuthorizationId, Money Amount);

/// <param name="IdempotencyKey">
/// The merchant's key for this refund. The processor does each refund of a payment once per key, so a
/// retry with the same key never refunds twice.
/// </param>
public sealed record RefundRequest(Guid AuthorizationId, string IdempotencyKey, Money Amount);

/// <param name="Reason">Why the payment was declined, as reported by the processor.</param>
public sealed record AuthorizationResult(AuthorizationOutcome Outcome, string? Reason = null);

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
