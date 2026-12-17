using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Payments;

internal sealed class PaymentRepository(PaymentOrchestratorDbContext context) : IPaymentRepository
{
    public void Add(Payment payment) => context.Set<Payment>().Add(payment);

    // Filtered by merchant as well as by id: another merchant's payment is "not found".
    public Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        context.Set<Payment>().AsNoTracking()
            .FirstOrDefaultAsync(payment => payment.Id == paymentId && payment.MerchantId == merchantId, cancellationToken);
}
