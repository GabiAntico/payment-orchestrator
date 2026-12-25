using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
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

    // Keyset paging on (AuthorizationExpiresAt, Id), served by the (Status, AuthorizationExpiresAt) index: each page starts
    // after the previous one, so payments that could not be expired never hide the ones behind them.
    public async Task<IReadOnlyList<DueAuthorization>> FindExpiredAuthorizationsAsync(
        DateTimeOffset expiredBy, DueAuthorization? after, int limit, CancellationToken cancellationToken)
    {
        var due = context.Set<Payment>()
            .Where(payment => payment.Status == PaymentStatus.Authorized && payment.AuthorizationExpiresAt <= expiredBy);
        if (after is not null)
        {
            due = due.Where(payment =>
                payment.AuthorizationExpiresAt > after.ExpiresAt
                || (payment.AuthorizationExpiresAt == after.ExpiresAt && payment.Id.CompareTo(after.PaymentId) > 0));
        }

        return await due
            .OrderBy(payment => payment.AuthorizationExpiresAt)
            .ThenBy(payment => payment.Id)
            .Take(limit)
            .Select(payment => new DueAuthorization(payment.MerchantId, payment.Id, payment.AuthorizationExpiresAt!.Value))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PaymentEvent>?> FindEventsAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken)
    {
        if (!await context.Set<Payment>().AnyAsync(payment => payment.MerchantId == merchantId && payment.Id == paymentId, cancellationToken))
        {
            return null;
        }

        return await context.Set<PaymentEvent>()
            .AsNoTracking()
            .Where(paymentEvent => paymentEvent.MerchantId == merchantId && paymentEvent.PaymentId == paymentId)
            .OrderBy(paymentEvent => paymentEvent.Number)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PaymentSummary>> ListAsync(
        Guid merchantId, PaymentFilter filter, Guid? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var merchantPayments = context.Set<Payment>().AsNoTracking().Where(payment => payment.MerchantId == merchantId);
        var page = merchantPayments;
        if (filter.Status is { } status)
        {
            page = page.Where(payment => payment.Status == status);
        }

        // Exact, served by the (MerchantId, Reference) index: the merchant looks up one order's payments.
        if (filter.Reference is { } reference)
        {
            page = page.Where(payment => payment.Reference == reference);
        }

        if (filter.Processor is { } processor)
        {
            page = page.Where(payment => payment.Processor == processor);
        }

        // Whole UTC days: from the start of the first one to the start of the day after the last one.
        if (filter.From is { } from)
        {
            var start = StartOf(from);
            page = page.Where(payment => payment.CreatedAt >= start);
        }

        // The last day DateOnly has needs no upper bound: there is no day after it.
        if (filter.To is { } to && to != DateOnly.MaxValue)
        {
            var end = StartOf(to.AddDays(1));
            page = page.Where(payment => payment.CreatedAt < end);
        }

        // Keyset paging in the list's own order (creation time, then id, both descending), served by the
        // (MerchantId, CreatedAt, Id) index: a page reads only its own rows, however deep it is (D-038).
        if (after is not null)
        {
            var cursor = await merchantPayments
                .Where(payment => payment.Id == after)
                .Select(payment => new { payment.CreatedAt, payment.Id })
                .FirstOrDefaultAsync(cancellationToken);
            if (cursor is null)
            {
                return [];
            }

            page = page.Where(payment =>
                payment.CreatedAt < cursor.CreatedAt
                || (payment.CreatedAt == cursor.CreatedAt && payment.Id.CompareTo(cursor.Id) < 0));
        }

        // Only the payment's own columns: no attempts or refunds are loaded for a list.
        return await page
            .OrderByDescending(payment => payment.CreatedAt)
            .ThenByDescending(payment => payment.Id)
            .Take(limit)
            .Select(payment => new PaymentSummary(
                payment.Id,
                payment.Reference,
                new Money(payment.Amount.Amount, payment.Amount.Currency),
                payment.Status,
                payment.StatusReason,
                payment.Processor,
                new Money(payment.RefundedAmount.Amount, payment.RefundedAmount.Currency),
                payment.CreatedAt,
                payment.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UnknownPayment>> FindUnknownChangedBeforeAsync(
        DateTimeOffset changedBefore, UnknownPayment? after, int limit, CancellationToken cancellationToken)
    {
        var unknown = context.Set<Payment>()
            .Where(payment => payment.Status == PaymentStatus.Unknown && payment.UpdatedAt <= changedBefore);
        if (after is not null)
        {
            unknown = unknown.Where(payment =>
                payment.UpdatedAt > after.UpdatedAt
                || (payment.UpdatedAt == after.UpdatedAt && payment.Id.CompareTo(after.PaymentId) > 0));
        }

        return await unknown
            .OrderBy(payment => payment.UpdatedAt)
            .ThenBy(payment => payment.Id)
            .Take(limit)
            .Select(payment => new UnknownPayment(payment.MerchantId, payment.Id, payment.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    private static DateTimeOffset StartOf(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    // Filtered by merchant as well as by id: another merchant's payment is "not found". Refunds and
    // attempts are part of the payment: the refundable amount and failover depend on them.
    private IQueryable<Payment> Query(Guid merchantId, Guid paymentId) =>
        context.Set<Payment>()
            .Include(payment => payment.Refunds)
            // In order: the domain reads the latest attempt as the last one.
            .Include(payment => payment.Attempts.OrderBy(attempt => attempt.Number))
            .Where(payment => payment.Id == paymentId && payment.MerchantId == merchantId);
}
