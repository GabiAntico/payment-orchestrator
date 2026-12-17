using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

public interface IPaymentRepository
{
    void Add(Payment payment);

    /// <summary>The merchant's payment, or null if it does not exist or belongs to another merchant.</summary>
    Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken);

    /// <summary>Like <see cref="FindAsync"/>, but tracked: changes to it are saved by the unit of work.</summary>
    Task<Payment?> FindForUpdateAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken);
}
