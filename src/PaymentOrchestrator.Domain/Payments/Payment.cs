using System.Collections.Frozen;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Domain.Payments;

/// <summary>
/// A merchant's payment and its state machine. Every change goes through a method that checks the
/// rules first and changes nothing when one is broken.
/// </summary>
public sealed class Payment
{
    /// <summary>An authorization not captured within this time expires.</summary>
    public static readonly TimeSpan AuthorizationLifetime = TimeSpan.FromDays(7);

    public const int MaxPaymentMethodTokenLength = 64;

    public const int MaxStatusReasonLength = 100;

    public const int MaxProcessorLength = 20;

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

    // For EF Core, which creates the object and then sets its properties.
    private Payment() => PaymentMethodToken = string.Empty;

    private Payment(Guid id, Guid merchantId, Money amount, string paymentMethodToken, DateTimeOffset now)
    {
        Id = id;
        MerchantId = merchantId;
        Amount = amount;
        PaymentMethodToken = paymentMethodToken;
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

    public PaymentStatus Status { get; private set; }

    /// <summary>
    /// The processor the payment was sent to, which also captures, voids and refunds it. Null when no
    /// processor accepted the payment.
    /// </summary>
    public string? Processor { get; private set; }

    /// <summary>Why the payment is Declined, Failed or Unknown, as reported by the processor.</summary>
    public string? StatusReason { get; private set; }

    public Money RefundedAmount { get; private set; }

    public IReadOnlyList<PaymentRefund> Refunds => refunds;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? AuthorizedAt { get; private set; }

    public DateTimeOffset? CapturedAt { get; private set; }

    public DateTimeOffset? AuthorizationExpiresAt => AuthorizedAt + AuthorizationLifetime;

    /// <summary>How much can still be refunded: the captured amount minus previous refunds.</summary>
    public Money RefundableAmount =>
        Status is PaymentStatus.Captured or PaymentStatus.PartiallyRefunded ? Amount - RefundedAmount : Money.Zero(Amount.Currency);

    public static bool CanTransition(PaymentStatus from, PaymentStatus to) =>
        AllowedTransitions.TryGetValue(from, out var targets) && targets.Contains(to);

    public static Payment Create(Guid merchantId, Money amount, string paymentMethodToken, DateTimeOffset now)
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

        return new Payment(Guid.CreateVersion7(now), merchantId, amount, paymentMethodToken, now);
    }

    /// <summary>Chooses the processor to send a Pending payment to, before it is called.</summary>
    /// <exception cref="InvalidOperationException">The payment was already processed.</exception>
    public void RouteTo(string processor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processor);
        if (processor.Length > MaxProcessorLength)
        {
            throw new ArgumentException($"A processor name cannot be longer than {MaxProcessorLength} characters.", nameof(processor));
        }

        // The orchestrator's own step, never a merchant's request: breaking it is a bug.
        if (Status != PaymentStatus.Pending)
        {
            throw new InvalidOperationException($"A {Status} payment was already processed: it cannot change processor.");
        }

        Processor = processor;
    }

    /// <summary>A processor approved the payment, or an Unknown payment turned out approved.</summary>
    public void Authorize(DateTimeOffset now)
    {
        TransitionTo(PaymentStatus.Authorized, now);
        AuthorizedAt = now;
        StatusReason = null;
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

        TransitionTo(PaymentStatus.Captured, now);
        CapturedAt = now;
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

    private void TransitionWithReason(PaymentStatus to, string reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (reason.Length > MaxStatusReasonLength)
        {
            throw new ArgumentException($"The reason cannot be longer than {MaxStatusReasonLength} characters.", nameof(reason));
        }

        TransitionTo(to, now);
        StatusReason = reason;
    }

    private void TransitionTo(PaymentStatus to, DateTimeOffset now)
    {
        EnsureCanTransition(to);
        Status = to;
        UpdatedAt = now;
    }

    private void EnsureCanTransition(PaymentStatus to)
    {
        if (!CanTransition(Status, to))
        {
            throw new InvalidPaymentTransitionException(Status, to);
        }
    }
}
