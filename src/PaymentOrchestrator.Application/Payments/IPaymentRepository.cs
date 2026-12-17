using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public interface IPaymentRepository
{
    void Add(Payment payment);

    /// <summary>The merchant's payment, or null if it does not exist or belongs to another merchant.</summary>
    Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken);
}
