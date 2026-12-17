using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>A payment processor. The ones in this project are simulated (docs/PRODUCT.md).</summary>
public interface IPaymentProcessor
{
    Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken);
}

/// <param name="IdempotencyKey">
/// The processor treats every request with the same key as one, so a retry can never charge twice.
/// </param>
public sealed record AuthorizationRequest(Guid IdempotencyKey, Money Amount, string PaymentMethodToken);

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
