using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Domain.Payments;

public sealed class InvalidPaymentTransitionException(PaymentStatus from, PaymentStatus to)
    : DomainException(DomainErrorCodes.InvalidPaymentTransition, $"A {from} payment cannot become {to}.")
{
    public PaymentStatus From { get; } = from;

    public PaymentStatus To { get; } = to;
}
