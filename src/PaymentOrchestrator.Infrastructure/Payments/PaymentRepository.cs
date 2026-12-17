using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Payments;

internal sealed class PaymentRepository(PaymentOrchestratorDbContext context) : IPaymentRepository
{
    public void Add(Payment payment) => context.Set<Payment>().Add(payment);

    public Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        Query(merchantId, paymentId).AsNoTracking().FirstOrDefaultAsync(cancellationToken);

    public Task<Payment?> FindForUpdateAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
        Query(merchantId, paymentId).FirstOrDefaultAsync(cancellationToken);

    // Filtered by merchant as well as by id: another merchant's payment is "not found". Refunds are
    // part of the payment: the refundable amount depends on them.
    private IQueryable<Payment> Query(Guid merchantId, Guid paymentId) =>
        context.Set<Payment>()
            .Include(payment => payment.Refunds)
            .Where(payment => payment.Id == paymentId && payment.MerchantId == merchantId);
}
