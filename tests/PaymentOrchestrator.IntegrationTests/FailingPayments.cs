using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>
/// Loading these payments for an update fails, like a deadlock or a timeout that keeps coming back: for
/// the jobs, which must go on with the other payments.
/// </summary>
internal sealed class FailingPayments
{
    public HashSet<Guid> Ids { get; } = [];

    public void Decorate(IServiceCollection services)
    {
        var original = services.Last(service => service.ServiceType == typeof(IPaymentRepository));
        services.Remove(original);
        services.AddScoped<IPaymentRepository>(provider => new Repository(
            (IPaymentRepository)ActivatorUtilities.CreateInstance(provider, original.ImplementationType!), Ids));
    }

    private sealed class Repository(IPaymentRepository inner, HashSet<Guid> failing) : IPaymentRepository
    {
        public void Add(Payment payment) => inner.Add(payment);

        public Task<Payment?> FindAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
            inner.FindAsync(merchantId, paymentId, cancellationToken);

        public Task<IReadOnlyList<PaymentEvent>?> FindEventsAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
            inner.FindEventsAsync(merchantId, paymentId, cancellationToken);

        public Task<IReadOnlyList<PaymentSummary>> ListAsync(
            Guid merchantId, PaymentFilter filter, Guid? after, int limit, CancellationToken cancellationToken) =>
            inner.ListAsync(merchantId, filter, after, limit, cancellationToken);

        public Task<Payment?> FindForUpdateAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
            failing.Contains(paymentId)
                ? throw new TimeoutException("The database did not answer in time.")
                : inner.FindForUpdateAsync(merchantId, paymentId, cancellationToken);

        public Task<IReadOnlyList<DueAuthorization>> FindAuthorizedBeforeAsync(
            DateTimeOffset authorizedBefore, DueAuthorization? after, int limit, CancellationToken cancellationToken) =>
            inner.FindAuthorizedBeforeAsync(authorizedBefore, after, limit, cancellationToken);

        public Task<IReadOnlyList<UnknownPayment>> FindUnknownChangedBeforeAsync(
            DateTimeOffset changedBefore, UnknownPayment? after, int limit, CancellationToken cancellationToken) =>
            inner.FindUnknownChangedBeforeAsync(changedBefore, after, limit, cancellationToken);
    }
}
