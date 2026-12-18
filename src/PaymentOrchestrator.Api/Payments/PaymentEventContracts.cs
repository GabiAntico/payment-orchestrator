using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Api.Payments;

/// <summary>A change of a payment's status. Webhooks will deliver this same shape (plan PR 11b).</summary>
/// <param name="Id">Unique per event: a repeated delivery of the same event has the same id.</param>
/// <param name="Type">What happened: <c>payment.</c> and the new status in snake_case, such as <c>payment.partially_refunded</c>.</param>
/// <param name="Number">1 for the payment's first event, then 2, 3…: the order of the changes, even if their deliveries arrive out of order.</param>
/// <param name="Data">The payment right after the change.</param>
public sealed record PaymentEventResponse(Guid Id, string Type, int Number, DateTimeOffset OccurredAt, PaymentEventData Data)
{
    public static PaymentEventResponse From(PaymentEvent paymentEvent) =>
        new(
            paymentEvent.Id,
            paymentEvent.Type,
            paymentEvent.Number,
            paymentEvent.OccurredAt,
            new PaymentEventData(
                paymentEvent.PaymentId,
                paymentEvent.Status,
                paymentEvent.Amount.Amount,
                paymentEvent.Amount.Currency,
                paymentEvent.RefundedAmount.Amount,
                paymentEvent.StatusReason,
                paymentEvent.Processor));
}

/// <param name="Amount">In minor units: 1050 is 10.50.</param>
/// <param name="RefundedAmount">In minor units, in the payment's currency.</param>
/// <param name="StatusReason">Why the payment is Declined, Failed or Unknown.</param>
public sealed record PaymentEventData(
    Guid PaymentId,
    PaymentStatus Status,
    long Amount,
    Currency Currency,
    long RefundedAmount,
    string? StatusReason,
    string? Processor);
