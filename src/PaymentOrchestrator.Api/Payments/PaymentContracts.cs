using FluentValidation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Api.Payments;

/// <param name="Amount">In minor units: 1050 is 10.50.</param>
/// <param name="PaymentMethodToken">A test token (docs/PRODUCT.md). Never a card number.</param>
public sealed record CreatePaymentRequest(long Amount, Currency Currency, string PaymentMethodToken);

public sealed class CreatePaymentRequestValidator : AbstractValidator<CreatePaymentRequest>
{
    public CreatePaymentRequestValidator()
    {
        RuleFor(request => request.Amount).GreaterThan(0);
        RuleFor(request => request.Currency).IsInEnum();
        RuleFor(request => request.PaymentMethodToken).NotEmpty().MaximumLength(Payment.MaxPaymentMethodTokenLength);
    }
}

/// <param name="Amount">In minor units: 1050 is 10.50.</param>
/// <param name="StatusReason">Why the payment is Declined, Failed or Unknown.</param>
/// <param name="Processor">The processor the payment was sent to; null when none accepted it.</param>
public sealed record PaymentResponse(
    Guid Id,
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
    DateTimeOffset? CapturedAt)
{
    public static PaymentResponse From(Payment payment) =>
        new(
            payment.Id,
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
            payment.CapturedAt);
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
