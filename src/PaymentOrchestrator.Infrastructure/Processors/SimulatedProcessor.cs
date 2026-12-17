using PaymentOrchestrator.Application.Payments;

namespace PaymentOrchestrator.Infrastructure.Processors;

/// <summary>
/// A simulated processor, one per profile in <see cref="SimulatedProcessors"/>. Its outcome depends only on
/// the test token, so tests and demos are repeatable (docs/PRODUCT.md, "Test tokens"). Every other token
/// is approved. Tokens naming one processor (<c>tok_alpha_unavailable</c>) fail only there, to show failover.
/// </summary>
internal sealed class SimulatedProcessor(ProcessorProfile profile) : IPaymentProcessor
{
    public const string DeclinedInsufficientFunds = "tok_declined_insufficient_funds";
    public const string DeclinedCardBlocked = "tok_declined_card_blocked";
    public const string Unavailable = "tok_processor_unavailable";
    public const string Timeout = "tok_processor_timeout";

    // Fail only at this processor: the others approve, so failover can be seen.
    private readonly string unavailableHere = $"tok_{profile.Name}_unavailable";
    private readonly string timeoutHere = $"tok_{profile.Name}_timeout";

    public ProcessorProfile Profile => profile;

    public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.PaymentMethodToken switch
        {
            DeclinedInsufficientFunds => new AuthorizationResult(AuthorizationOutcome.Declined, "insufficient_funds"),
            DeclinedCardBlocked => new AuthorizationResult(AuthorizationOutcome.Declined, "card_blocked"),
            Unavailable => new AuthorizationResult(AuthorizationOutcome.Unavailable),
            Timeout => new AuthorizationResult(AuthorizationOutcome.Timeout),
            var token when token == unavailableHere => new AuthorizationResult(AuthorizationOutcome.Unavailable),
            var token when token == timeoutHere => new AuthorizationResult(AuthorizationOutcome.Timeout),
            _ => new AuthorizationResult(AuthorizationOutcome.Approved),
        });

    // Every authorization this simulator approved can be captured or voided, and every capture refunded.
    public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);
}
