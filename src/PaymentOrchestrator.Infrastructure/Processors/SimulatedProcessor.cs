using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Processors;

/// <summary>
/// A simulated processor, one per profile in <see cref="SimulatedProcessors"/>. Its outcome depends only on
/// the test token, so tests and demos are repeatable (docs/PRODUCT.md, "Test tokens"). Every other token
/// is approved. Tokens naming one processor (<c>tok_alpha_unavailable</c>) fail only there, to show failover.
/// </summary>
/// <remarks>
/// It keeps what it did in its own records (<see cref="SimulatorOperation"/>, D-032), as a real processor
/// would: status queries are answered from them, after a restart too.
/// </remarks>
internal sealed class SimulatedProcessor(ProcessorProfile profile, IServiceScopeFactory scopes, TimeProvider timeProvider) : IPaymentProcessor
{
    public const string DeclinedInsufficientFunds = "tok_declined_insufficient_funds";
    public const string DeclinedCardBlocked = "tok_declined_card_blocked";
    public const string Unavailable = "tok_processor_unavailable";

    /// <summary>The answer is lost, but the processor did authorize the payment: a status query finds it.</summary>
    public const string Timeout = "tok_processor_timeout";

    /// <summary>The answer is lost and the processor never processed the request: a status query does not find it.</summary>
    public const string TimeoutNotProcessed = "tok_processor_timeout_not_processed";

    // Approved, but the capture is settled wrong, so reconciliation has something to find (D-035).
    public const string SettlementMissing = "tok_settlement_missing";
    public const string SettlementAmountMismatch = "tok_settlement_amount_mismatch";
    public const string SettlementFeeMismatch = "tok_settlement_fee_mismatch";

    // Fail only at this processor: the others approve, so failover can be seen.
    private readonly string unavailableHere = $"tok_{profile.Name}_unavailable";
    private readonly string timeoutHere = $"tok_{profile.Name}_timeout";

    public ProcessorProfile Profile => profile;

    public async Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (answer, processed) = request.PaymentMethodToken switch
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

        if (processed is not null)
        {
            await RecordAsync(SimulatorOperation.Authorization(
                profile.Name,
                request.AttemptId,
                request.Amount,
                processed.Status == AuthorizationStatus.Approved,
                processed.Reason,
                timeProvider.GetUtcNow(),
                FaultFor(request.PaymentMethodToken)));
        }

        return answer;
    }

    public async Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var scope = scopes.CreateAsyncScope();
        var authorization = await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<SimulatorOperation>()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                operation => operation.Processor == profile.Name
                    && operation.AuthorizationId == query.AuthorizationId
                    && operation.Kind == SimulatorOperationKind.Authorization,
                cancellationToken);

        return authorization switch
        {
            null => new AuthorizationStatusResult(AuthorizationStatus.NotFound),
            { Approved: true } => Approved(),
            _ => new AuthorizationStatusResult(AuthorizationStatus.Declined, authorization.Reason),
        };
    }

    // Every authorization this simulator approved can be captured or voided, and every capture refunded. It
    // accepts both a capture and a void of one authorization, which a real processor would not: reconciliation
    // reports it as a status mismatch (D-020, D-035).
    public async Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RecordAsync(SimulatorOperation.Of(profile.Name, SimulatorOperationKind.Capture, request.AuthorizationId, request.Amount, timeProvider.GetUtcNow()));
        return true;
    }

    public async Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RecordAsync(SimulatorOperation.Of(profile.Name, SimulatorOperationKind.Void, request.AuthorizationId, request.Amount, timeProvider.GetUtcNow()));
        return true;
    }

    public async Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RecordAsync(SimulatorOperation.Of(
            profile.Name, SimulatorOperationKind.Refund, request.AuthorizationId, request.Amount, timeProvider.GetUtcNow(), request.IdempotencyKey));
        return true;
    }

    /// <summary>
    /// Saves what the processor did, in a transaction of its own. A repeated request is the same operation:
    /// the first record stays. Never cancelled by the caller: a processor does not undo its work because
    /// the client stopped waiting.
    /// </summary>
    private async Task RecordAsync(SimulatorOperation operation)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>();
        if (await ExistsAsync(context, operation))
        {
            return;
        }

        context.Set<SimulatorOperation>().Add(operation);
        try
        {
            await context.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException exception) when (context.IsUniqueConstraintViolation(exception))
        {
            // The same request, recorded at the same moment by another call: one operation.
        }
    }

    private static Task<bool> ExistsAsync(PaymentOrchestratorDbContext context, SimulatorOperation operation) =>
        context.Set<SimulatorOperation>().AnyAsync(
            existing => existing.Processor == operation.Processor
                && existing.AuthorizationId == operation.AuthorizationId
                && existing.Kind == operation.Kind
                && existing.Key == operation.Key,
            CancellationToken.None);

    private static (AuthorizationResult, AuthorizationStatusResult?) Declined(string reason) =>
        (new AuthorizationResult(AuthorizationOutcome.Declined, reason), new AuthorizationStatusResult(AuthorizationStatus.Declined, reason));

    private static AuthorizationStatusResult Approved() => new(AuthorizationStatus.Approved);

    private static SettlementFault? FaultFor(string token) => token switch
    {
        SettlementMissing => SettlementFault.LeftOut,
        SettlementAmountMismatch => SettlementFault.WrongAmount,
        SettlementFeeMismatch => SettlementFault.WrongFee,
        _ => null,
    };
}
