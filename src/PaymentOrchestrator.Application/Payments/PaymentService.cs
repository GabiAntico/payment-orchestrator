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
    /// <summary>
    /// How long the orchestrator waits for a processor. Well under <see cref="IdempotencyRecord.AbandonedAfter"/>,
    /// so a request whose key counts as abandoned is no longer waiting for its processor.
    /// </summary>
    public static readonly TimeSpan ProcessorCallTimeout = TimeSpan.FromSeconds(30);

    // Reasons stored on the payment when the orchestrator, not the issuer, decides the status.
    public const string NoProcessorAvailable = "no_processor_available";
    public const string ProcessorTimeout = "processor_timeout";
    public const string ProcessorError = "processor_error";
    public const string ProcessingInterrupted = "processing_interrupted";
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
            // A concurrent request with the same key saved its payment first and is still running.
            // The client's retry gets that request's answer.
            return new(CreatePaymentStatus.KeyInUse);
        }

        // From the processor call on, the customer may be charged: the outcome is saved even if the
        // client gives up, so it is never lost. The payment id is the processor's idempotency key.
        var result = await AuthorizeAsync(new AuthorizationRequest(payment.Id, payment.Amount, payment.PaymentMethodToken));
        var now = timeProvider.GetUtcNow();
        Apply(result, payment, now);
        record.Complete(now);
        try
        {
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (ConcurrencyConflictException)
        {
            // The key was completed meanwhile: this request took so long that a retry recovered it as
            // abandoned. Nothing of this request was saved; the retry's answer stands (D-019).
            return await ReplayAsync(merchantId, payment.Id);
        }

        return new(CreatePaymentStatus.Created, payment);
    }

    /// <summary>The merchant's payment, or null if it does not exist or belongs to another merchant.</summary>
    public Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        payments.FindAsync(merchantId, paymentId, cancellationToken);

    private async Task<CreatePaymentResult> ReuseAsync(
        IdempotencyRecord record, string requestHash, CancellationToken cancellationToken) =>
        record.Check(requestHash, timeProvider.GetUtcNow()) switch
        {
            IdempotencyCheck.Replay => await ReplayAsync(record.MerchantId, record.PaymentId, cancellationToken),
            IdempotencyCheck.InProgress => new(CreatePaymentStatus.KeyInUse),
            IdempotencyCheck.Abandoned => await RecoverAsync(record.MerchantId, record.Key, cancellationToken),
            _ => new(CreatePaymentStatus.KeyReusedWithDifferentRequest),
        };

    private async Task<CreatePaymentResult> ReplayAsync(
        Guid merchantId, Guid paymentId, CancellationToken cancellationToken = default) =>
        new(
            CreatePaymentStatus.Replayed,
            await payments.FindAsync(merchantId, paymentId, cancellationToken)
                ?? throw new InvalidOperationException($"The payment '{paymentId}' of an idempotency key does not exist."));

    /// <summary>
    /// Finishes a request that stopped between saving its payment and saving the processor's answer
    /// (a crash, a failed save). The processor may have charged, so the payment becomes Unknown, to be
    /// resolved by a status query (plan PR 10), and the key is completed: the retry gets the payment (D-019).
    /// </summary>
    private async Task<CreatePaymentResult> RecoverAsync(Guid merchantId, string key, CancellationToken cancellationToken)
    {
        // Loaded again, tracked, to change them.
        var record = await idempotencyRecords.FindForUpdateAsync(merchantId, key, cancellationToken)
            ?? throw new InvalidOperationException($"The idempotency key '{key}' does not exist.");
        var payment = await payments.FindForUpdateAsync(merchantId, record.PaymentId, cancellationToken)
            ?? throw new InvalidOperationException($"The payment of idempotency key '{key}' does not exist.");

        if (record.CompletedAt is not null)
        {
            return new(CreatePaymentStatus.Replayed, payment);
        }

        var now = timeProvider.GetUtcNow();
        if (payment.Status == PaymentStatus.Pending)
        {
            payment.MarkUnknown(ProcessingInterrupted, now);
        }

        record.Complete(now);
        try
        {
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (ConcurrencyConflictException)
        {
            // Another request completed the key first (a concurrent recovery): its answer stands.
            return await ReplayAsync(merchantId, payment.Id);
        }

        return new(CreatePaymentStatus.Replayed, payment);
    }

    /// <summary>The processor's answer, a Timeout after <see cref="ProcessorCallTimeout"/>, or null when the call failed.</summary>
    private async Task<AuthorizationResult?> AuthorizeAsync(AuthorizationRequest request)
    {
        using var timeout = new CancellationTokenSource(ProcessorCallTimeout, timeProvider);
        try
        {
            // WaitAsync stops waiting even for a processor that ignores the cancellation.
            return await processor.AuthorizeAsync(request, timeout.Token).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            logger.LogWarning("The processor did not answer in time for payment {PaymentId}.", request.IdempotencyKey);
            return new AuthorizationResult(AuthorizationOutcome.Timeout);
        }
        catch (Exception exception)
        {
            // A network error, a bug: the request may have reached the processor, so the payment
            // becomes Unknown instead of leaving it Pending and its idempotency key in use.
            logger.LogError(exception, "The processor call failed for payment {PaymentId}; its outcome is unknown.", request.IdempotencyKey);
            return null;
        }
    }

    // The reason comes from the processor: it must never break the save of an answer that may be a charge.
    private static string DeclineReason(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? DeclinedWithoutReason
        : reason.Length > Payment.MaxStatusReasonLength ? reason[..Payment.MaxStatusReasonLength]
        : reason;

    // The failover rules of docs/PRODUCT.md, for a route of a single processor.
    private static void Apply(AuthorizationResult? result, Payment payment, DateTimeOffset now)
    {
        switch (result?.Outcome)
        {
            case AuthorizationOutcome.Approved:
                payment.Authorize(now);
                break;
            case AuthorizationOutcome.Declined:
                payment.Decline(DeclineReason(result!.Reason), now);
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
                // No answer, or one this code does not understand: the processor may have charged.
                payment.MarkUnknown(ProcessorError, now);
                break;
        }
    }
}
