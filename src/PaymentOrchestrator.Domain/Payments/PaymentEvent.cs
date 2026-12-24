using System.Text.RegularExpressions;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Domain.Payments;

/// <summary>
/// A change of a payment's status, with what the payment looked like right after it. Written in the same
/// transaction as the change, so a saved change always has its event and an event never describes a change
/// that was not saved (the transactional outbox, D-028). Never changed afterwards.
/// </summary>
public sealed partial class PaymentEvent
{
    public const int MaxTypeLength = 40;

    // For EF Core, which creates the object and then sets its properties.
    private PaymentEvent() => Type = string.Empty;

    private PaymentEvent(Payment payment, DateTimeOffset occurredAt)
    {
        Id = Guid.CreateVersion7(occurredAt);
        MerchantId = payment.MerchantId;
        PaymentId = payment.Id;
        Number = payment.LastEventNumber;
        Type = TypeOf(payment.Status);
        Status = payment.Status;
        Amount = payment.Amount;
        RefundedAmount = payment.RefundedAmount;
        StatusReason = payment.StatusReason;
        Processor = payment.Processor;
        Reference = payment.Reference;
        OccurredAt = occurredAt;
    }

    /// <summary>Unique: a receiver can tell a repeated delivery of the same event by it.</summary>
    public Guid Id { get; private set; }

    public Guid MerchantId { get; private set; }

    public Guid PaymentId { get; private set; }

    /// <summary>
    /// 1 for the payment's first event, then 2, 3…: the order the changes happened in, even when two share a
    /// timestamp. Unique per payment: it is saved with the payment, whose concurrency check (D-020) lets only
    /// one change at a time take the next number.
    /// </summary>
    public int Number { get; private set; }

    /// <summary>What happened, such as <c>payment.authorized</c> or <c>payment.partially_refunded</c>.</summary>
    public string Type { get; private set; }

    /// <summary>The payment's status after the change.</summary>
    public PaymentStatus Status { get; private set; }

    public Money Amount { get; private set; }

    /// <summary>How much of the payment was refunded, after the change.</summary>
    public Money RefundedAmount { get; private set; }

    public string? StatusReason { get; private set; }

    public string? Processor { get; private set; }

    /// <summary>The payment's <see cref="Payment.Reference"/>, so a webhook names the merchant's order.</summary>
    public string? Reference { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The event type of a change to <paramref name="status"/>: <c>PartiallyRefunded</c> is <c>payment.partially_refunded</c>.</summary>
    public static string TypeOf(PaymentStatus status) =>
        "payment." + WordStart().Replace(status.ToString(), "_$1").ToLowerInvariant();

    internal static PaymentEvent Of(Payment payment, DateTimeOffset occurredAt) => new(payment, occurredAt);

    // An upper-case letter that is not the first one: where snake_case puts an underscore.
    [GeneratedRegex("(?<!^)([A-Z])")]
    private static partial Regex WordStart();
}
