using System.Collections.Frozen;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Domain.Payments;

/// <summary>
/// A merchant's payment and its state machine. Every change goes through a method that checks the
/// rules first and changes nothing when one is broken.
/// </summary>
public sealed class Payment
{
    /// <summary>An authorization not captured within this time expires, unless its processor holds the funds for another time.</summary>
    public static readonly TimeSpan DefaultAuthorizationLifetime = TimeSpan.FromDays(7);

    public const int MaxPaymentMethodTokenLength = 64;

    public const int MaxStatusReasonLength = 100;

    public const int MaxProcessorLength = 20;

    public const int MaxReferenceLength = 64;

    public const int MaxProcessorPaymentIdLength = 64;

    // The whole state machine in one table: from each status, the statuses it can move to.
    // Statuses missing from the table are final.
    private static readonly FrozenDictionary<PaymentStatus, PaymentStatus[]> AllowedTransitions =
        new Dictionary<PaymentStatus, PaymentStatus[]>
        {
            [PaymentStatus.Pending] = [PaymentStatus.Authorized, PaymentStatus.Declined, PaymentStatus.Failed, PaymentStatus.Unknown],
            [PaymentStatus.Unknown] = [PaymentStatus.Authorized, PaymentStatus.Declined, PaymentStatus.Failed],
            [PaymentStatus.Authorized] = [PaymentStatus.Captured, PaymentStatus.Voided, PaymentStatus.Expired],
            [PaymentStatus.Captured] = [PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded],
            [PaymentStatus.PartiallyRefunded] = [PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded],
        }.ToFrozenDictionary();

    private readonly List<PaymentRefund> refunds = [];

    private readonly List<PaymentAttempt> attempts = [];

    // Status changes not saved yet: the persistence layer saves them with the payment, in the same transaction (D-028).
    private readonly List<PaymentEvent> newEvents = [];

    // For EF Core, which creates the object and then sets its properties.
    private Payment() => PaymentMethodToken = string.Empty;

    private Payment(Guid id, Guid merchantId, Money amount, string paymentMethodToken, string? reference, DateTimeOffset now)
    {
        Id = id;
        MerchantId = merchantId;
        Amount = amount;
        PaymentMethodToken = paymentMethodToken;
        Reference = reference;
        Status = PaymentStatus.Pending;
        RefundedAmount = Money.Zero(amount.Currency);
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid MerchantId { get; private set; }

    /// <summary>The amount to authorize and, later, capture in full.</summary>
    public Money Amount { get; private set; }

    /// <summary>A test token that stands for the customer's payment method. Never a card number.</summary>
    public string PaymentMethodToken { get; private set; }

    /// <summary>
    /// The merchant's own id for what is paid, such as an order number: optional, never changed, and searchable. Not
    /// unique: an order paid again after a decline has two payments with its reference.
    /// </summary>
    public string? Reference { get; private set; }

    public PaymentStatus Status { get; private set; }

    /// <summary>
    /// The processor of the latest attempt: the one that authorized the payment, which also captures,
    /// voids and refunds it. Null when no processor accepted the payment.
    /// </summary>
    public string? Processor { get; private set; }

    /// <summary>
    /// The id <see cref="Processor"/> knows the authorization by: the latest attempt's id. Sent with
    /// every capture, void and refund.
    /// </summary>
    public Guid? ProcessorReference { get; private set; }

    /// <summary>
    /// <see cref="Processor"/>'s own id for the payment; null when it gave none. Sent with every capture, void and
    /// refund next to <see cref="ProcessorReference"/> (D-057).
    /// </summary>
    public string? ProcessorPaymentId => attempts.Count > 0 ? attempts[^1].ProcessorPaymentId : null;

    /// <summary>Every call to a processor to authorize the payment, in order.</summary>
    public IReadOnlyList<PaymentAttempt> Attempts => attempts;

    /// <summary>
    /// The status changes made since the payment was loaded or last saved, oldest first. The persistence
    /// layer saves them in the same transaction as the payment, then calls <see cref="ClearNewEvents"/> (D-028).
    /// </summary>
    public IReadOnlyList<PaymentEvent> NewEvents => newEvents;

    /// <summary>The number of the payment's latest event: its events are numbered 1, 2, 3… in the order they happened.</summary>
    public int LastEventNumber { get; private set; }

    /// <summary>The new events were saved: they are no longer new.</summary>
    public void ClearNewEvents() => newEvents.Clear();

    /// <summary>Why the payment is Declined, Failed or Unknown, as reported by the processor.</summary>
    public string? StatusReason { get; private set; }

    public Money RefundedAmount { get; private set; }

    public IReadOnlyList<PaymentRefund> Refunds => refunds;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? AuthorizedAt { get; private set; }

    public DateTimeOffset? CapturedAt { get; private set; }

    /// <summary>
    /// When the authorization can no longer be captured. Saved when the payment is authorized, so a change in the
    /// processor's lifetime never moves the date the merchant was given (D-056).
    /// </summary>
    public DateTimeOffset? AuthorizationExpiresAt { get; private set; }

    /// <summary>How much can still be refunded: the captured amount minus previous refunds.</summary>
    public Money RefundableAmount =>
        Status is PaymentStatus.Captured or PaymentStatus.PartiallyRefunded ? Amount - RefundedAmount : Money.Zero(Amount.Currency);

    public static bool CanTransition(PaymentStatus from, PaymentStatus to) =>
        AllowedTransitions.TryGetValue(from, out var targets) && targets.Contains(to);

    public static Payment Create(
        Guid merchantId, Money amount, string paymentMethodToken, DateTimeOffset now, string? reference = null)
    {
        if (merchantId == Guid.Empty)
        {
            throw new ArgumentException("A payment belongs to a merchant.", nameof(merchantId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(paymentMethodToken);
        if (paymentMethodToken.Length > MaxPaymentMethodTokenLength)
        {
            throw new ArgumentException(
                $"The payment method token cannot be longer than {MaxPaymentMethodTokenLength} characters.", nameof(paymentMethodToken));
        }

        if (amount.IsZero)
        {
            throw new DomainException(DomainErrorCodes.InvalidPaymentAmount, "The amount must be greater than zero.");
        }

        if (reference is not null && !IsValidReference(reference))
        {
            throw new ArgumentException(
                $"A reference has 1 to {MaxReferenceLength} visible ASCII characters, with no spaces.", nameof(reference));
        }

        return new Payment(Guid.CreateVersion7(now), merchantId, amount, paymentMethodToken, reference, now);
    }

    /// <summary>
    /// 1 to <see cref="MaxReferenceLength"/> visible ASCII characters, with no spaces: safe in a URL, a log line and a
    /// CSV cell, and matched exactly by the payments list.
    /// </summary>
    public static bool IsValidReference(string reference) =>
        reference is { Length: > 0 and <= MaxReferenceLength } && IsVisibleAscii(reference);

    /// <summary>1 to <see cref="MaxProcessorPaymentIdLength"/> visible ASCII characters, with no spaces.</summary>
    public static bool IsValidProcessorPaymentId(string id) =>
        id is { Length: > 0 and <= MaxProcessorPaymentIdLength } && IsVisibleAscii(id);

    private static bool IsVisibleAscii(string text) => text.All(character => character is > ' ' and <= '~');

    /// <summary>
    /// Starts an attempt to authorize the payment with a processor, before calling it. A new attempt
    /// is only allowed after one that was Unavailable: any other answer may have charged the customer,
    /// and trying another processor could charge twice (docs/PRODUCT.md, "Failover").
    /// </summary>
    /// <exception cref="InvalidOperationException">The payment was processed, or its latest attempt may have charged.</exception>
    public PaymentAttempt StartAttempt(string processor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processor);
        if (processor.Length > MaxProcessorLength)
        {
            throw new ArgumentException($"A processor name cannot be longer than {MaxProcessorLength} characters.", nameof(processor));
        }

        // The orchestrator's own step, never a merchant's request: breaking it is a bug.
        if (Status != PaymentStatus.Pending)
        {
            throw new InvalidOperationException($"A {Status} payment was already processed: it cannot be sent to a processor again.");
        }

        if (attempts.Count > 0 && attempts[^1].Outcome != AttemptOutcome.Unavailable)
        {
            throw new InvalidOperationException(
                $"Attempt {attempts[^1].Number} ended {attempts[^1].Outcome?.ToString() ?? "without an answer"}: another processor could charge twice.");
        }

        var attempt = new PaymentAttempt(Guid.CreateVersion7(now), attempts.Count + 1, processor, now);
        attempts.Add(attempt);
        Processor = processor;
        ProcessorReference = attempt.Id;
        return attempt;
    }

    /// <summary>Records what the processor answered to the attempt in progress. The status changes separately.</summary>
    /// <exception cref="InvalidOperationException">No attempt is in progress.</exception>
    public void CompleteAttempt(AttemptOutcome outcome, string? reason, DateTimeOffset now)
    {
        if (attempts.Count == 0)
        {
            throw new InvalidOperationException("The payment has no attempt to complete.");
        }

        attempts[^1].Complete(outcome, reason, now);
    }

    /// <summary>The processor of the latest attempt gave its own id for the payment. It never changes afterwards.</summary>
    /// <exception cref="ArgumentException">See <see cref="IsValidProcessorPaymentId"/>.</exception>
    /// <exception cref="InvalidOperationException">No attempt was made, or it already has another id.</exception>
    public void IdentifyAtProcessor(string processorPaymentId)
    {
        if (attempts.Count == 0)
        {
            throw new InvalidOperationException("The payment was not sent to any processor.");
        }

        attempts[^1].Identify(processorPaymentId);
    }

    /// <summary>A processor approved the payment, or an Unknown payment turned out approved.</summary>
    /// <param name="lifetime">How long the processor holds the funds; <see cref="DefaultAuthorizationLifetime"/> if null.</param>
    public void Authorize(DateTimeOffset now, TimeSpan? lifetime = null) => TransitionToAuthorized(now, now, lifetime);

    /// <summary>
    /// An Unknown payment turned out authorized: the processor says so (D-027). It counts as authorized
    /// from when its latest attempt started: the processor cannot have authorized it earlier, so its
    /// authorization never outlives the processor's.
    /// </summary>
    /// <param name="lifetime">How long the processor holds the funds; <see cref="DefaultAuthorizationLifetime"/> if null.</param>
    /// <exception cref="InvalidOperationException">The payment is not Unknown.</exception>
    public void ResolveAsAuthorized(DateTimeOffset now, TimeSpan? lifetime = null)
    {
        // Only the orchestrator resolves payments, never a merchant's request: breaking it is a bug.
        if (Status != PaymentStatus.Unknown)
        {
            throw new InvalidOperationException($"Only an Unknown payment can be resolved; this one is {Status}.");
        }

        TransitionToAuthorized(now, attempts.Count > 0 ? attempts[^1].StartedAt : CreatedAt, lifetime);
    }

    /// <summary>The issuer refused the payment, for example for insufficient funds.</summary>
    public void Decline(string reason, DateTimeOffset now) => TransitionWithReason(PaymentStatus.Declined, reason, now);

    /// <summary>No processor could process the payment; the customer was not charged.</summary>
    public void Fail(string reason, DateTimeOffset now) => TransitionWithReason(PaymentStatus.Failed, reason, now);

    /// <summary>A processor may have charged the customer but did not confirm it (for example, a timeout).</summary>
    public void MarkUnknown(string reason, DateTimeOffset now) => TransitionWithReason(PaymentStatus.Unknown, reason, now);

    /// <summary>Collects the whole authorized amount (partial captures are out of scope).</summary>
    public void Capture(DateTimeOffset now)
    {
        EnsureCanTransition(PaymentStatus.Captured);
        if (now >= AuthorizationExpiresAt)
        {
            throw new DomainException(DomainErrorCodes.AuthorizationExpired, "The authorization expired and can no longer be captured.");
        }

        TransitionTo(PaymentStatus.Captured, now, () => CapturedAt = now);
    }

    /// <summary>Releases the authorized funds without collecting them.</summary>
    public void Void(DateTimeOffset now) => TransitionTo(PaymentStatus.Voided, now);

    /// <summary>Marks an authorization that was not captured in time.</summary>
    public void Expire(DateTimeOffset now)
    {
        EnsureCanTransition(PaymentStatus.Expired);
        if (now < AuthorizationExpiresAt)
        {
            throw new DomainException(DomainErrorCodes.AuthorizationNotYetExpired, "The authorization has not expired yet.");
        }

        TransitionTo(PaymentStatus.Expired, now);
    }

    /// <summary>Returns part or all of the captured amount. The refunds never add up to more than it.</summary>
    public PaymentRefund Refund(Money amount, DateTimeOffset now)
    {
        // Captured and PartiallyRefunded can both reach Refunded: that is the "can be refunded" check.
        EnsureCanTransition(PaymentStatus.Refunded);
        if (amount.Currency != Amount.Currency)
        {
            throw new DomainException(DomainErrorCodes.CurrencyMismatch, $"The refund must be in {Amount.Currency}.");
        }

        if (amount.IsZero)
        {
            throw new DomainException(DomainErrorCodes.InvalidPaymentAmount, "The refund must be greater than zero.");
        }

        if (amount > RefundableAmount)
        {
            throw new DomainException(
                DomainErrorCodes.RefundExceedsCapturedAmount, $"Only {RefundableAmount} can still be refunded.");
        }

        RefundedAmount += amount;
        var refund = new PaymentRefund(Guid.CreateVersion7(now), amount, now);
        refunds.Add(refund);
        TransitionTo(RefundedAmount == Amount ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded, now);

        return refund;
    }

    private void TransitionToAuthorized(DateTimeOffset now, DateTimeOffset authorizedAt, TimeSpan? lifetime)
    {
        var held = lifetime ?? DefaultAuthorizationLifetime;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(held, TimeSpan.Zero, nameof(lifetime));
        TransitionTo(PaymentStatus.Authorized, now, () =>
        {
            AuthorizedAt = authorizedAt;
            AuthorizationExpiresAt = authorizedAt + held;
            StatusReason = null;
        });
    }

    private void TransitionWithReason(PaymentStatus to, string reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Length > MaxStatusReasonLength)
        {
            throw new ArgumentException($"The reason cannot be longer than {MaxStatusReasonLength} characters.", nameof(reason));
        }

        TransitionTo(to, now, () => StatusReason = reason);
    }

    // Every status change ends here, after the fields that go with it are set, and records its event (D-028).
    private void TransitionTo(PaymentStatus to, DateTimeOffset now, Action? alsoChange = null)
    {
        EnsureCanTransition(to);
        Status = to;
        UpdatedAt = now;
        alsoChange?.Invoke();
        LastEventNumber++;
        newEvents.Add(PaymentEvent.Of(this, now));
    }

    private void EnsureCanTransition(PaymentStatus to)
    {
        if (!CanTransition(Status, to))
        {
            throw new InvalidPaymentTransitionException(Status, to);
        }
    }
}
