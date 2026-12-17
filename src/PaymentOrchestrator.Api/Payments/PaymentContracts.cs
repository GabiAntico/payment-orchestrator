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
public sealed record PaymentResponse(
    Guid Id,
    long Amount,
    Currency Currency,
    PaymentStatus Status,
    string? StatusReason,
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
            payment.PaymentMethodToken,
            payment.RefundedAmount.Amount,
            payment.CreatedAt,
            payment.UpdatedAt,
            payment.AuthorizedAt,
            payment.AuthorizationExpiresAt,
            payment.CapturedAt);
}
