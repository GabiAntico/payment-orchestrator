using System.Collections.Concurrent;
using PaymentOrchestrator.Application.Payments;

namespace PaymentOrchestrator.Infrastructure.Processors;

/// <summary>
/// A simulated processor, one per profile in <see cref="SimulatedProcessors"/>. Its outcome depends only on
/// the test token, so tests and demos are repeatable (docs/PRODUCT.md, "Test tokens"). Every other token
/// is approved. Tokens naming one processor (<c>tok_alpha_unavailable</c>) fail only there, to show failover.
/// </summary>
/// <remarks>
/// It remembers what it did with each authorization, to answer status queries (D-027). Only in memory:
/// after a restart it no longer knows earlier authorizations and answers NotFound, which a real processor,
/// with its own database, would not.
/// </remarks>
internal sealed class SimulatedProcessor(ProcessorProfile profile) : IPaymentProcessor
{
    public const string DeclinedInsufficientFunds = "tok_declined_insufficient_funds";
    public const string DeclinedCardBlocked = "tok_declined_card_blocked";
    public const string Unavailable = "tok_processor_unavailable";

    /// <summary>The answer is lost, but the processor did authorize the payment: a status query finds it.</summary>
    public const string Timeout = "tok_processor_timeout";

    /// <summary>The answer is lost and the processor never processed the request: a status query does not find it.</summary>
    public const string TimeoutNotProcessed = "tok_processor_timeout_not_processed";

    // Fail only at this processor: the others approve, so failover can be seen.
    private readonly string unavailableHere = $"tok_{profile.Name}_unavailable";
    private readonly string timeoutHere = $"tok_{profile.Name}_timeout";

    // What this processor did with each authorization it processed, by the id it was sent with.
    private readonly ConcurrentDictionary<Guid, AuthorizationStatusResult> processed = new();

    public ProcessorProfile Profile => profile;

    public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken)
    {
        var (answer, done) = request.PaymentMethodToken switch
        {
            DeclinedInsufficientFunds => Declined("insufficient_funds"),
            DeclinedCardBlocked => Declined("card_blocked"),
            Unavailable => (new AuthorizationResult(AuthorizationOutcome.Unavailable), null),
            TimeoutNotProcessed => (new AuthorizationResult(AuthorizationOutcome.Timeout), null),
            Timeout => (new AuthorizationResult(AuthorizationOutcome.Timeout), Approved()),
            var token when token == unavailableHere => (new AuthorizationResult(AuthorizationOutcome.Unavailable), null),
            var token when token == timeoutHere => (new AuthorizationResult(AuthorizationOutcome.Timeout), Approved()),
            _ => (new AuthorizationResult(AuthorizationOutcome.Approved), Approved()),
        };

        // Repeated requests with the same id are one authorization: the first outcome stays.
        if (done is not null)
        {
            processed.TryAdd(request.AttemptId, done);
        }

        return Task.FromResult(answer);
    }

    public Task<AuthorizationStatusResult> GetAuthorizationAsync(Guid authorizationId, CancellationToken cancellationToken) =>
        Task.FromResult(processed.GetValueOrDefault(authorizationId) ?? new AuthorizationStatusResult(AuthorizationStatus.NotFound));

    // Every authorization this simulator approved can be captured or voided, and every capture refunded.
    public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    private static (AuthorizationResult, AuthorizationStatusResult?) Declined(string reason) =>
        (new AuthorizationResult(AuthorizationOutcome.Declined, reason), new AuthorizationStatusResult(AuthorizationStatus.Declined, reason));

    private static AuthorizationStatusResult Approved() => new(AuthorizationStatus.Approved);
}
