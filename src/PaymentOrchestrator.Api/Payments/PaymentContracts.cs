using FluentValidation;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Api.Payments;

/// <param name="Amount">In minor units: 1050 is 10.50.</param>
/// <param name="PaymentMethodToken">
/// A test token (docs/PRODUCT.md), or one made by a processor's own card form, which only that processor takes. Never
/// a card number.
/// </param>
/// <param name="Reference">
/// Optional: your own id for what is paid, such as an order number. 1 to 64 visible ASCII characters, with no spaces.
/// Returned with the payment, sent in its webhooks, and searchable: <c>GET /api/v1/payments?reference=…</c>.
/// </param>
public sealed record CreatePaymentRequest(long Amount, Currency Currency, string PaymentMethodToken, string? Reference = null);

public sealed class CreatePaymentRequestValidator : AbstractValidator<CreatePaymentRequest>
{
    public CreatePaymentRequestValidator()
    {
        RuleFor(request => request.Amount).GreaterThan(0);
        RuleFor(request => request.Currency).IsInEnum();
        RuleFor(request => request.PaymentMethodToken).NotEmpty().MaximumLength(Payment.MaxPaymentMethodTokenLength);
        RuleFor(request => request.Reference)
            .Must(reference => Payment.IsValidReference(reference!))
            .When(request => request.Reference is not null)
            .WithMessage($"A reference has 1 to {Payment.MaxReferenceLength} visible ASCII characters, with no spaces.");
    }
}

/// <param name="Amount">In minor units: 1050 is 10.50.</param>
/// <param name="StatusReason">Why the payment is Declined, Failed or Unknown.</param>
/// <param name="Processor">The processor of the latest attempt, which authorized the payment; null when none accepted it.</param>
/// <param name="Attempts">Every call to a processor to authorize the payment, in order (failover).</param>
/// <param name="Reference">Your own id for what is paid, as you sent it; null when you sent none.</param>
/// <param name="Refunds">Every refund of the payment, oldest first.</param>
public sealed record PaymentResponse(
    Guid Id,
    string? Reference,
    long Amount,
    Currency Currency,
    PaymentStatus Status,
    string? StatusReason,
    string? Processor,
    string PaymentMethodToken,
    long RefundedAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AuthorizedAt,
    DateTimeOffset? AuthorizationExpiresAt,
    DateTimeOffset? CapturedAt,
    IReadOnlyList<PaymentAttemptResponse> Attempts,
    IReadOnlyList<PaymentRefundResponse> Refunds)
{
    public static PaymentResponse From(Payment payment) =>
        new(
            payment.Id,
            payment.Reference,
            payment.Amount.Amount,
            payment.Amount.Currency,
            payment.Status,
            payment.StatusReason,
            payment.Processor,
            payment.PaymentMethodToken,
            payment.RefundedAmount.Amount,
            payment.CreatedAt,
            payment.UpdatedAt,
            payment.AuthorizedAt,
            payment.AuthorizationExpiresAt,
            payment.CapturedAt,
            [.. payment.Attempts.Select(PaymentAttemptResponse.From)],
            [.. payment.Refunds.OrderBy(refund => refund.CreatedAt).ThenBy(refund => refund.Id).Select(PaymentRefundResponse.From)]);
}

/// <param name="Amount">In minor units: 300 is 3.00. At most what is left to refund.</param>
/// <param name="Currency">Must be the payment's currency.</param>
public sealed record RefundPaymentRequest(long Amount, Currency Currency);

public sealed class RefundPaymentRequestValidator : AbstractValidator<RefundPaymentRequest>
{
    public RefundPaymentRequestValidator()
    {
        RuleFor(request => request.Amount).GreaterThan(0);
        RuleFor(request => request.Currency).IsInEnum();
    }
}

/// <param name="Amount">This refund, in minor units.</param>
/// <param name="PaymentStatus">The payment after the refund: PartiallyRefunded or Refunded.</param>
/// <param name="PaymentRefundedAmount">Everything refunded from the payment so far, in minor units.</param>
public sealed record RefundResponse(
    Guid Id,
    Guid PaymentId,
    long Amount,
    Currency Currency,
    DateTimeOffset CreatedAt,
    PaymentStatus PaymentStatus,
    long PaymentRefundedAmount)
{
    public static RefundResponse From(Payment payment, PaymentRefund refund) =>
        new(
            refund.Id,
            payment.Id,
            refund.Amount.Amount,
            refund.Amount.Currency,
            refund.CreatedAt,
            payment.Status,
            payment.RefundedAmount.Amount);
}

/// <param name="Number">1 for the first attempt, 2 for the first failover, and so on.</param>
/// <param name="Outcome">Null while the call is in progress, or if it never finished.</param>
/// <param name="Reason">Why the issuer declined, when <paramref name="Outcome"/> is Declined.</param>
/// <param name="ProcessorPaymentId">The processor's own id for the payment, to find it there; null when it gave none.</param>
/// <param name="DurationMs">How long the processor took to answer, in milliseconds.</param>
public sealed record PaymentAttemptResponse(
    int Number,
    string Processor,
    AttemptOutcome? Outcome,
    string? Reason,
    string? ProcessorPaymentId,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    long? DurationMs)
{
    public static PaymentAttemptResponse From(PaymentAttempt attempt) =>
        new(
            attempt.Number,
            attempt.Processor,
            attempt.Outcome,
            attempt.Reason,
            attempt.ProcessorPaymentId,
            attempt.StartedAt,
            attempt.CompletedAt,
            attempt.DurationMs);
}

/// <summary>A payment in a list: its own fields, without attempts. <c>GET /api/v1/payments/{id}</c> has them all.</summary>
/// <param name="Amount">In minor units: 1050 is 10.50.</param>
/// <param name="Reference">Your own id for what is paid; null when you sent none.</param>
/// <param name="RefundedAmount">Everything refunded so far, in minor units.</param>
public sealed record PaymentSummaryResponse(
    Guid Id,
    string? Reference,
    long Amount,
    Currency Currency,
    PaymentStatus Status,
    string? StatusReason,
    string? Processor,
    long RefundedAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static PaymentSummaryResponse From(PaymentSummary payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return new(
            payment.Id,
            payment.Reference,
            payment.Amount.Amount,
            payment.Amount.Currency,
            payment.Status,
            payment.StatusReason,
            payment.Processor,
            payment.RefundedAmount.Amount,
            payment.CreatedAt,
            payment.UpdatedAt);
    }
}

/// <param name="Items">Newest first.</param>
/// <param name="NextAfter">Pass it as <c>after</c> for the next page; null on the last page.</param>
public sealed record PaymentPage(IReadOnlyList<PaymentSummaryResponse> Items, Guid? NextAfter);

/// <summary>A refund, as the payment's detail lists it.</summary>
/// <param name="Amount">In minor units, in the payment's currency.</param>
public sealed record PaymentRefundResponse(Guid Id, long Amount, Currency Currency, DateTimeOffset CreatedAt)
{
    public static PaymentRefundResponse From(PaymentRefund refund)
    {
        ArgumentNullException.ThrowIfNull(refund);
        return new(refund.Id, refund.Amount.Amount, refund.Amount.Currency, refund.CreatedAt);
    }
}
