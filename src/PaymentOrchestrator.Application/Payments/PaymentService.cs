using Microsoft.Extensions.Logging;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Routing;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>Use cases for payments.</summary>
public sealed class PaymentService(
    IPaymentRepository payments,
    IIdempotencyRecordRepository idempotencyRecords,
    ProcessorRouter processors,
    ProcessorCircuitBreaker circuitBreaker,
    IMerchantRoutingRepository routings,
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
    public const string NotProcessed = "not_processed";
    private const string DeclinedWithoutReason = "declined";

    /// <summary>An Unknown payment is first asked about this long after its last change: a processor asked too soon often cannot tell yet.</summary>
    public static readonly TimeSpan ResolveUnknownAfter = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long after its latest attempt started a "not found" from the processor is believed (D-027). Before
    /// that, the request may still be on its way or in a queue at the processor, and could still be processed.
    /// </summary>
    public static readonly TimeSpan NotFoundIsFinalAfter = TimeSpan.FromMinutes(10);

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

        var payment = Payment.Create(
            merchantId, command.Amount, command.PaymentMethodToken, timeProvider.GetUtcNow(), command.Reference);

        // The merchant's first matching rule chooses the route (D-024).
        var routing = await routings.FindAsync(merchantId, cancellationToken);
        // Processors whose circuit is open are skipped (D-026).
        var remaining = new Queue<IPaymentProcessor>(
            processors.Route(command.Amount, command.PaymentMethodToken, routing?.Match(command.Amount)));
        var first = NextAvailable(remaining, payment.Id);
        if (first is not null)
        {
            payment.StartAttempt(first.Processor.Profile.Name, payment.CreatedAt);
        }

        var record = IdempotencyRecord.Start(merchantId, idempotencyKey, requestHash, payment.Id, payment.CreatedAt);
        payments.Add(payment);
        idempotencyRecords.Add(record);
        try
        {
            // Saved with its first attempt before calling the processor: from now on, a retry with this
            // key finds this payment, and the attempt says which processor was asked.
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            // A concurrent request with the same key saved its payment first and is still running.
            // The client's retry gets that request's answer. The processor will not be called.
            ReleaseIfAcquired(first);
            return new(CreatePaymentStatus.KeyInUse);
        }

        // From the first processor call on, the customer may be charged: every outcome is saved even
        // if the client gives up, so it is never lost.
        var outcome = await AuthorizeAlongRouteAsync(payment, first, remaining);
        if (outcome.RecoveredByRetry)
        {
            // Recovered as abandoned by a retry while failing over: the retry's answer stands (D-019).
            return await ReplayAsync(merchantId, payment.Id);
        }

        var now = timeProvider.GetUtcNow();
        Apply(outcome.LastAnswer, payment, now);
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

    /// <summary>
    /// Tries the route's processors in order, one attempt each, while they answer Unavailable: nothing
    /// was charged, so the next one is safe. Any other answer ends the route, because the customer may
    /// have been charged (docs/PRODUCT.md, "Failover"; D-025). Each new attempt is saved before its call.
    /// </summary>
    /// <param name="candidate">The first processor, whose attempt is already saved; null when none is available.</param>
    /// <param name="remaining">The rest of the route, in order; processors whose circuit is open are skipped.</param>
    private async Task<RouteOutcome> AuthorizeAlongRouteAsync(
        Payment payment, Candidate? candidate, Queue<IPaymentProcessor> remaining)
    {
        // No processor available (none accepts the currency, or every circuit is open): the same as
        // every processor being unavailable. Nothing is charged.
        AuthorizationResult? result = new(AuthorizationOutcome.Unavailable);
        while (candidate is not null)
        {
            var processor = candidate.Processor;
            var request = new AuthorizationRequest(payment.ProcessorReference!.Value, payment.Amount, payment.PaymentMethodToken);
            result = await CallProcessorAsync<AuthorizationResult?>(
                async token => await processor.AuthorizeAsync(request, token),
                onTimeout: new AuthorizationResult(AuthorizationOutcome.Timeout),
                onError: null,
                "authorization",
                payment.Id);
            RecordHealth(candidate.Lease, result);
            payment.CompleteAttempt(
                OutcomeOf(result),
                result?.Outcome == AuthorizationOutcome.Declined ? DeclineReason(result.Reason) : null,
                timeProvider.GetUtcNow());
            Identify(payment, result?.ProcessorPaymentId);

            if (result?.Outcome != AuthorizationOutcome.Unavailable)
            {
                break;
            }

            var now = timeProvider.GetUtcNow();
            if (!HasTimeForAnotherAttempt(payment, now))
            {
                logger.LogWarning(
                    "No time left to fail over payment {PaymentId} after {Attempts} attempts.", payment.Id, payment.Attempts.Count);
                break;
            }

            var next = NextAvailable(remaining, payment.Id);
            if (next is null)
            {
                break;
            }

            logger.LogWarning(
                "Processor {Processor} was unavailable for payment {PaymentId}; failing over to {Next}.",
                processor.Profile.Name,
                payment.Id,
                next.Processor.Profile.Name);
            payment.StartAttempt(next.Processor.Profile.Name, now);
            try
            {
                // The previous attempt's outcome and the new attempt, before the new call.
                await unitOfWork.SaveChangesAsync(CancellationToken.None);
            }
            catch (ConcurrencyConflictException)
            {
                ReleaseIfAcquired(next);
                return new(result, RecoveredByRetry: true);
            }

            candidate = next;
        }

        return new(result, RecoveredByRetry: false);
    }

    // The next processor of the route whose circuit lets an attempt through (D-026).
    private Candidate? NextAvailable(Queue<IPaymentProcessor> remaining, Guid paymentId)
    {
        while (remaining.TryDequeue(out var processor))
        {
            if (circuitBreaker.TryAcquire(processor.Profile.Name) is { } lease)
            {
                return new(processor, lease);
            }

            logger.LogInformation(
                "Skipping processor {Processor} for payment {PaymentId}: its circuit is open.", processor.Profile.Name, paymentId);
        }

        return null;
    }

    // An answer, even a decline, means the processor works; anything else counts against it.
    private void RecordHealth(CircuitLease lease, AuthorizationResult? result)
    {
        if (result?.Outcome is AuthorizationOutcome.Approved or AuthorizationOutcome.Declined)
        {
            circuitBreaker.RecordSuccess(lease);
        }
        else
        {
            circuitBreaker.RecordFailure(lease);
        }
    }

    private void ReleaseIfAcquired(Candidate? candidate)
    {
        if (candidate is not null)
        {
            circuitBreaker.Release(candidate.Lease);
        }
    }

    /// <summary>A processor of the route, with its circuit's lease for this attempt (D-026).</summary>
    private sealed record Candidate(IPaymentProcessor Processor, CircuitLease Lease);

    /// <param name="LastAnswer">The last processor's answer: null for none at all, Unavailable for an empty route.</param>
    /// <param name="RecoveredByRetry">A retry recovered the payment as abandoned while failing over (D-019).</param>
    private sealed record RouteOutcome(AuthorizationResult? LastAnswer, bool RecoveredByRetry);

    // A new attempt may take a whole ProcessorCallTimeout: it must end before the key counts as
    // abandoned, or a retry could mark the payment Unknown while this request still waits (D-019).
    private static bool HasTimeForAnotherAttempt(Payment payment, DateTimeOffset now) =>
        now - payment.CreatedAt + ProcessorCallTimeout < IdempotencyRecord.AbandonedAfter;

    private static AttemptOutcome OutcomeOf(AuthorizationResult? result) => result?.Outcome switch
    {
        AuthorizationOutcome.Approved => AttemptOutcome.Approved,
        AuthorizationOutcome.Declined => AttemptOutcome.Declined,
        AuthorizationOutcome.Unavailable => AttemptOutcome.Unavailable,
        AuthorizationOutcome.Timeout => AttemptOutcome.Timeout,
        _ => AttemptOutcome.Error,
    };

    /// <summary>The merchant's payment, or null if it does not exist or belongs to another merchant.</summary>
    public Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        payments.FindAsync(merchantId, paymentId, cancellationToken);

    /// <summary>The merchant's payments that match the filter, newest first; a page of at most <paramref name="limit"/>.</summary>
    public Task<IReadOnlyList<PaymentSummary>> ListAsync(
        Guid merchantId, PaymentFilter filter, Guid? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        return payments.ListAsync(merchantId, filter, after, limit, cancellationToken);
    }

    /// <summary>The status changes of the merchant's payment, oldest first; null if it does not exist or belongs to another merchant.</summary>
    public Task<IReadOnlyList<PaymentEvent>?> FindEventsAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        payments.FindEventsAsync(merchantId, paymentId, cancellationToken);

    /// <summary>Collects the whole authorized amount.</summary>
    /// <exception cref="DomainException">The payment is not Authorized, or its authorization expired.</exception>
    public Task<PaymentOperationResult> CaptureAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        ChangeAsync(
            merchantId,
            paymentId,
            "capture",
            (payment, now) => payment.Capture(now),
            (processor, request, token) => processor.CaptureAsync(request, token),
            cancellationToken);

    /// <summary>Releases the authorized amount without collecting it.</summary>
    /// <exception cref="DomainException">The payment is not Authorized.</exception>
    public Task<PaymentOperationResult> VoidAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        ChangeAsync(
            merchantId,
            paymentId,
            "void",
            (payment, now) => payment.Void(now),
            (processor, request, token) => processor.VoidAsync(request, token),
            cancellationToken);

    /// <summary>
    /// Returns part or all of a captured payment, at most once per idempotency key. Like a capture, it
    /// is checked first, then done by the processor, and saved only if the processor confirmed it (D-021).
    /// </summary>
    /// <exception cref="DomainException">Not refundable: not captured, another currency, more than what is left.</exception>
    /// <exception cref="ConcurrencyConflictException">Another request changed the payment at the same time.</exception>
    public async Task<RefundPaymentResult> RefundAsync(
        Guid merchantId, string idempotencyKey, RefundPaymentCommand command, CancellationToken cancellationToken)
    {
        var requestHash = command.Fingerprint();
        var existing = await idempotencyRecords.FindAsync(merchantId, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            // A refund's key is completed when it is saved, so the only good answer is a replay. Any
            // other means the key was used for a different request (another refund, or a payment).
            return existing.Check(requestHash, timeProvider.GetUtcNow()) == IdempotencyCheck.Replay && existing.RefundId is { } refundId
                ? await ReplayRefundAsync(merchantId, existing.PaymentId, refundId, cancellationToken)
                : new(RefundPaymentStatus.KeyReusedWithDifferentRequest);
        }

        var payment = await payments.FindForUpdateAsync(merchantId, command.PaymentId, cancellationToken);
        if (payment is null)
        {
            return new(RefundPaymentStatus.NotFound);
        }

        var refund = payment.Refund(command.Amount, timeProvider.GetUtcNow());

        var processor = ProcessorOf(payment);
        var request = new RefundRequest(
            payment.ProcessorReference.GetValueOrDefault(), idempotencyKey, command.Amount, payment.RefundedAmount, payment.ProcessorPaymentId);
        var confirmed = processor is not null && await CallProcessorAsync(
            token => processor.RefundAsync(request, token), onTimeout: false, onError: false, "refund", payment.Id);
        if (!confirmed)
        {
            // Nothing is saved. If the processor refunded without answering, the retry with the same
            // key gets its confirmation without a second refund.
            return new(RefundPaymentStatus.ProcessorUnavailable);
        }

        idempotencyRecords.Add(
            IdempotencyRecord.ForRefund(merchantId, idempotencyKey, requestHash, payment.Id, refund.Id, refund.CreatedAt));
        try
        {
            // The refund, the payment's new refunded amount and the key, in one transaction.
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (UniqueConstraintViolationException)
        {
            // A concurrent request with the same key saved first; the retry gets its refund.
            return new(RefundPaymentStatus.KeyInUse);
        }

        return new(RefundPaymentStatus.Created, payment, refund);
    }

    /// <summary>
    /// Authorized payments whose authorization is due to expire now, oldest first, one page at a time:
    /// pass the last one of a page as <paramref name="after"/> for the next.
    /// </summary>
    public Task<IReadOnlyList<DueAuthorization>> FindDueAuthorizationsAsync(
        DueAuthorization? after, int limit, CancellationToken cancellationToken) =>
        payments.FindExpiredAuthorizationsAsync(timeProvider.GetUtcNow(), after, limit, cancellationToken);

    /// <summary>
    /// Expires an authorization that was not captured in time. No processor call: processors release
    /// the funds of an expired authorization themselves. False when the payment no longer needs it.
    /// </summary>
    public async Task<bool> ExpireAsync(DueAuthorization reference, CancellationToken cancellationToken)
    {
        var payment = await payments.FindForUpdateAsync(reference.MerchantId, reference.PaymentId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (payment is not { Status: PaymentStatus.Authorized } || now < payment.AuthorizationExpiresAt)
        {
            return false;
        }

        payment.Expire(now);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Changed since it was read: captured or voided just in time, or expired by another
            // instance of the job. Either way it is no longer this job's.
            return false;
        }

        return true;
    }

    /// <summary>
    /// Unknown payments due for a status query, oldest change first, one page at a time: pass the last one
    /// of a page as <paramref name="after"/> for the next.
    /// </summary>
    public Task<IReadOnlyList<UnknownPayment>> FindUnknownPaymentsAsync(
        UnknownPayment? after, int limit, CancellationToken cancellationToken) =>
        payments.FindUnknownChangedBeforeAsync(timeProvider.GetUtcNow() - ResolveUnknownAfter, after, limit, cancellationToken);

    /// <summary>
    /// Asks the processor what it did with an Unknown payment's latest attempt, and settles the payment
    /// when it can tell (D-027): Authorized, Declined, or Failed when it never processed it. Anything
    /// else leaves it Unknown, for the next run or for reconciliation.
    /// </summary>
    public async Task<UnknownResolution> ResolveUnknownAsync(UnknownPayment reference, CancellationToken cancellationToken)
    {
        var payment = await payments.FindForUpdateAsync(reference.MerchantId, reference.PaymentId, cancellationToken);
        if (payment is not { Status: PaymentStatus.Unknown })
        {
            return UnknownResolution.NotNeeded;
        }

        var status = payment.Processor is null
            // No processor was ever asked (the request stopped before routing it): nothing was charged.
            ? new AuthorizationStatusResult(AuthorizationStatus.NotFound)
            : await QueryAuthorizationAsync(payment);
        var now = timeProvider.GetUtcNow();
        var resolution = Resolve(payment, status, now);
        if (resolution == UnknownResolution.StillUnknown)
        {
            return resolution;
        }

        try
        {
            // The processor's answer is saved even if the job is stopping.
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (ConcurrencyConflictException)
        {
            // Changed since it was read, for example resolved by another instance of the job.
            return UnknownResolution.NotNeeded;
        }

        logger.LogInformation("Unknown payment {PaymentId} resolved as {Resolution}.", payment.Id, resolution);
        return resolution;
    }

    // Null when the processor cannot be asked now, or did not answer.
    private async Task<AuthorizationStatusResult?> QueryAuthorizationAsync(Payment payment)
    {
        var processor = ProcessorOf(payment);
        if (processor is null)
        {
            return null;
        }

        // A processor that keeps failing is not asked either: the payment waits for its circuit to close (D-026).
        if (circuitBreaker.StateOf(processor.Profile.Name) == CircuitState.Open)
        {
            return null;
        }

        var query = new AuthorizationQuery(
            payment.ProcessorReference.GetValueOrDefault(), payment.ProcessorPaymentId, LastAttemptStart(payment));
        return await CallProcessorAsync<AuthorizationStatusResult?>(
            async token => await processor.GetAuthorizationAsync(query, token),
            onTimeout: null,
            onError: null,
            "status query",
            payment.Id);
    }

    private UnknownResolution Resolve(Payment payment, AuthorizationStatusResult? status, DateTimeOffset now)
    {
        switch (status?.Status)
        {
            case AuthorizationStatus.Approved:
                Identify(payment, status.ProcessorPaymentId);
                payment.ResolveAsAuthorized(now, AuthorizationLifetimeOf(payment));
                return UnknownResolution.Authorized;
            case AuthorizationStatus.Declined:
                Identify(payment, status.ProcessorPaymentId);
                payment.Decline(DeclineReason(status.Reason), now);
                return UnknownResolution.Declined;
            case AuthorizationStatus.NotFound when now - LastAttemptStart(payment) >= NotFoundIsFinalAfter:
                payment.Fail(NotProcessed, now);
                return UnknownResolution.Failed;
            default:
                // Pending, no answer, or a "not found" too early to believe: ask again at the next run.
                return UnknownResolution.StillUnknown;
        }
    }

    // The processor just said it authorized the payment, so it is configured.
    private TimeSpan? AuthorizationLifetimeOf(Payment payment) =>
        payment.Processor is { } name ? processors.Find(name)?.Profile.AuthorizationLifetime : null;

    private static DateTimeOffset LastAttemptStart(Payment payment) =>
        payment.Attempts.Count > 0 ? payment.Attempts[^1].StartedAt : payment.CreatedAt;

    private async Task<RefundPaymentResult> ReplayRefundAsync(
        Guid merchantId, Guid paymentId, Guid refundId, CancellationToken cancellationToken)
    {
        var payment = await payments.FindAsync(merchantId, paymentId, cancellationToken)
            ?? throw new InvalidOperationException($"The payment '{paymentId}' of an idempotency key does not exist.");

        return new(RefundPaymentStatus.Replayed, payment, payment.Refunds.Single(refund => refund.Id == refundId));
    }

    /// <summary>
    /// Changes the payment in memory first, so a broken rule fails before the processor is called;
    /// then asks the processor, and saves only what it confirmed (D-020).
    /// </summary>
    /// <exception cref="ConcurrencyConflictException">Another request changed the payment at the same time.</exception>
    private async Task<PaymentOperationResult> ChangeAsync(
        Guid merchantId,
        Guid paymentId,
        string operation,
        Action<Payment, DateTimeOffset> change,
        Func<IPaymentProcessor, PaymentOperationRequest, CancellationToken, Task<bool>> callProcessor,
        CancellationToken cancellationToken)
    {
        var payment = await payments.FindForUpdateAsync(merchantId, paymentId, cancellationToken);
        if (payment is null)
        {
            return new(PaymentOperationStatus.NotFound);
        }

        change(payment, timeProvider.GetUtcNow());

        var processor = ProcessorOf(payment);
        var request = new PaymentOperationRequest(
            payment.ProcessorReference.GetValueOrDefault(), payment.Amount, payment.ProcessorPaymentId);
        var confirmed = processor is not null && await CallProcessorAsync(
            token => callProcessor(processor, request, token), onTimeout: false, onError: false, operation, payment.Id);
        if (!confirmed)
        {
            // Nothing is saved: the payment keeps its status. Even if the processor did it without
            // answering, a retry is safe, because the processor does each operation of a payment once.
            return new(PaymentOperationStatus.ProcessorUnavailable);
        }

        // The processor did it: save it even if the client gave up.
        await unitOfWork.SaveChangesAsync(CancellationToken.None);
        return new(PaymentOperationStatus.Done, payment);
    }

    // The processor that authorized the payment: only it can capture, void or refund it, by the id it
    // knows the authorization by (ProcessorReference). Null when it is no longer configured; the caller
    // answers "unavailable" and nothing changes.
    private IPaymentProcessor? ProcessorOf(Payment payment)
    {
        var processor = payment is { Processor: { } name, ProcessorReference: not null } ? processors.Find(name) : null;
        if (processor is null)
        {
            logger.LogError(
                "Payment {PaymentId} was sent to processor {Processor}, which is not configured.", payment.Id, payment.Processor);
        }

        return processor;
    }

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

    /// <summary>
    /// Calls the processor for at most <see cref="ProcessorCallTimeout"/>, ignoring the client's cancellation:
    /// once called, the processor may act, and its answer must not be lost. A failure never escapes, so
    /// the caller always records an outcome: <paramref name="onTimeout"/> or <paramref name="onError"/>.
    /// </summary>
    private async Task<T> CallProcessorAsync<T>(
        Func<CancellationToken, Task<T>> call, T onTimeout, T onError, string operation, Guid paymentId)
    {
        using var timeout = new CancellationTokenSource(ProcessorCallTimeout, timeProvider);
        try
        {
            // WaitAsync stops waiting even for a processor that ignores the cancellation.
            return await call(timeout.Token).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            logger.LogWarning("The processor did not answer the {Operation} of payment {PaymentId} in time.", operation, paymentId);
            return onTimeout;
        }
        catch (Exception exception)
        {
            // A network error, a bug: the request may have reached the processor.
            logger.LogError(exception, "The processor call for the {Operation} of payment {PaymentId} failed.", operation, paymentId);
            return onError;
        }
    }

    // The id comes from the processor: a bad one must never break the save of an answer that may be a charge.
    private void Identify(Payment payment, string? processorPaymentId)
    {
        if (processorPaymentId is null || processorPaymentId == payment.ProcessorPaymentId)
        {
            return;
        }

        if (payment.ProcessorPaymentId is not null || !Payment.IsValidProcessorPaymentId(processorPaymentId))
        {
            logger.LogError(
                "Processor {Processor} gave payment {PaymentId} an id that cannot be saved; the one it had, if any, stays.",
                payment.Processor,
                payment.Id);
            return;
        }

        payment.IdentifyAtProcessor(processorPaymentId);
    }

    // The reason comes from the processor: it must never break the save of an answer that may be a charge.
    private static string DeclineReason(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? DeclinedWithoutReason
        : reason.Length > Payment.MaxStatusReasonLength ? reason[..Payment.MaxStatusReasonLength]
        : reason;

    // The payment's status from the route's last answer (docs/PRODUCT.md, "Failover").
    private void Apply(AuthorizationResult? result, Payment payment, DateTimeOffset now)
    {
        switch (result?.Outcome)
        {
            case AuthorizationOutcome.Approved:
                payment.Authorize(now, AuthorizationLifetimeOf(payment));
                break;
            case AuthorizationOutcome.Declined:
                payment.Decline(DeclineReason(result!.Reason), now);
                break;
            case AuthorizationOutcome.Unavailable:
                // Every processor of the route refused before processing (or none accepts the
                // currency): nothing was charged.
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
