using Microsoft.Extensions.Logging;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>Use cases for payments.</summary>
public sealed class PaymentService(
    IPaymentRepository payments,
    IIdempotencyRecordRepository idempotencyRecords,
    IPaymentProcessor processor,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<PaymentService> logger)
{
    // Reasons stored on the payment when the orchestrator, not the issuer, decides the status.
    public const string NoProcessorAvailable = "no_processor_available";
    public const string ProcessorTimeout = "processor_timeout";
    public const string ProcessorError = "processor_error";
    private const string DeclinedWithoutReason = "declined";

    /// <summary>
    /// Creates a payment and authorizes it with the processor, at most once per idempotency key (D-019).
    /// </summary>
    public async Task<CreatePaymentResult> CreateAsync(
        Guid merchantId, string idempotencyKey, CreatePaymentCommand command, CancellationToken cancellationToken)
    {
        var requestHash = command.Fingerprint();
        var existing = await idempotencyRecords.FindAsync(merchantId, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return await ReuseAsync(existing, requestHash, cancellationToken);
        }

        var payment = Payment.Create(merchantId, command.Amount, command.PaymentMethodToken, timeProvider.GetUtcNow());
        var record = IdempotencyRecord.Start(merchantId, idempotencyKey, requestHash, payment.Id, payment.CreatedAt);
        payments.Add(payment);
        idempotencyRecords.Add(record);
        try
        {
            // Saved before calling the processor: from now on, a retry with this key finds this payment.
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            // A concurrent request with the same key saved its payment first: answer as if it had
            // been found above.
            var winner = await idempotencyRecords.FindAsync(merchantId, idempotencyKey, CancellationToken.None);
            return winner is null ? new(CreatePaymentStatus.KeyInUse) : await ReuseAsync(winner, requestHash, CancellationToken.None);
        }

        // From the processor call on, the customer may be charged: the outcome is saved even if the
        // client gives up, so it is never lost. The payment id is the processor's idempotency key.
        var result = await AuthorizeAsync(new AuthorizationRequest(payment.Id, payment.Amount, payment.PaymentMethodToken));
        var now = timeProvider.GetUtcNow();
        Apply(result, payment, now);
        record.Complete(now);
        await unitOfWork.SaveChangesAsync(CancellationToken.None);

        return new(CreatePaymentStatus.Created, payment);
    }

    /// <summary>The merchant's payment, or null if it does not exist or belongs to another merchant.</summary>
    public Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        payments.FindAsync(merchantId, paymentId, cancellationToken);

    private async Task<CreatePaymentResult> ReuseAsync(
        IdempotencyRecord record, string requestHash, CancellationToken cancellationToken) =>
        record.Check(requestHash) switch
        {
            IdempotencyCheck.Replay => new(
                CreatePaymentStatus.Replayed,
                await payments.FindAsync(record.MerchantId, record.PaymentId, cancellationToken)
                    ?? throw new InvalidOperationException($"The payment of idempotency key '{record.Key}' does not exist.")),
            IdempotencyCheck.InProgress => new(CreatePaymentStatus.KeyInUse),
            _ => new(CreatePaymentStatus.KeyReusedWithDifferentRequest),
        };

    /// <summary>The processor's answer, or null when the call failed without one.</summary>
    private async Task<AuthorizationResult?> AuthorizeAsync(AuthorizationRequest request)
    {
        try
        {
            return await processor.AuthorizeAsync(request, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // A network error, a timeout, a bug: the request may have reached the processor, so the
            // payment becomes Unknown instead of leaving it Pending and its idempotency key in use.
            logger.LogError(exception, "The processor call failed for payment {PaymentId}; its outcome is unknown.", request.IdempotencyKey);
            return null;
        }
    }

    // The failover rules of docs/PRODUCT.md, for a route of a single processor.
    private static void Apply(AuthorizationResult? result, Payment payment, DateTimeOffset now)
    {
        switch (result?.Outcome)
        {
            case null:
                payment.MarkUnknown(ProcessorError, now);
                break;
            case AuthorizationOutcome.Approved:
                payment.Authorize(now);
                break;
            case AuthorizationOutcome.Declined:
                payment.Decline(result!.Reason ?? DeclinedWithoutReason, now);
                break;
            case AuthorizationOutcome.Unavailable:
                // Nothing was charged. With one processor there is nothing to fail over to (plan PR 10).
                payment.Fail(NoProcessorAvailable, now);
                break;
            case AuthorizationOutcome.Timeout:
                // The processor may have charged the customer: never retry it elsewhere.
                payment.MarkUnknown(ProcessorTimeout, now);
                break;
            default:
                throw new InvalidOperationException($"Unexpected authorization outcome '{result?.Outcome}'.");
        }
    }
}
