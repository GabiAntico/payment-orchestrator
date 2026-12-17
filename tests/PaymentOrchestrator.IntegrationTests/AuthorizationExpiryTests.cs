using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The job looks at every merchant's payments. The clock starts in 2001, long before any other test's
// payments, so running the job here never expires theirs. The tests of this class run one at a time;
// a run may also expire what an earlier test of the class left Authorized, so counts are minimums.
public class AuthorizationExpiryTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Start = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Authorizations_not_captured_in_7_days_expire()
    {
        var time = new FakeTimeProvider(Start);
        await using var api = WithClock(time);
        var client = await api.MerchantClientAsync();
        var due = await client.CreatePaymentAsync();
        var captured = await client.CapturedPaymentAsync();
        var declined = await client.CreatePaymentAsync("tok_declined_insufficient_funds");
        time.Advance(TimeSpan.FromDays(1));
        var recent = await client.CreatePaymentAsync();

        time.Advance(Payment.AuthorizationLifetime - TimeSpan.FromDays(1));
        var expired = await RunJobAsync(api);

        expired.ShouldBeGreaterThanOrEqualTo(1);
        var expiredPayment = await client.GetPaymentAsync(due.Id);
        expiredPayment.Status.ShouldBe(PaymentStatus.Expired);
        expiredPayment.UpdatedAt.ShouldBe(time.GetUtcNow());
        (await client.GetPaymentAsync(captured.Id)).Status.ShouldBe(PaymentStatus.Captured);
        (await client.GetPaymentAsync(declined.Id)).Status.ShouldBe(PaymentStatus.Declined);
        (await client.GetPaymentAsync(recent.Id)).Status.ShouldBe(PaymentStatus.Authorized);

        time.Advance(TimeSpan.FromDays(1));
        await RunJobAsync(api);

        (await client.GetPaymentAsync(recent.Id)).Status.ShouldBe(PaymentStatus.Expired);
    }

    [Fact]
    public async Task An_expired_payment_can_no_longer_be_captured_and_a_second_run_changes_nothing()
    {
        var time = new FakeTimeProvider(Start.AddYears(1));
        await using var api = WithClock(time);
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync();
        time.Advance(Payment.AuthorizationLifetime);
        await RunJobAsync(api);
        var expiredAt = (await client.GetPaymentAsync(payment.Id)).UpdatedAt;

        time.Advance(TimeSpan.FromHours(1));
        (await RunJobAsync(api)).ShouldBe(0);

        (await client.GetPaymentAsync(payment.Id)).UpdatedAt.ShouldBe(expiredAt);
        var capture = await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken);
        await capture.ShouldBeProblemAsync(HttpStatusCode.Conflict, DomainErrorCodes.InvalidPaymentTransition);
    }

    [Fact]
    public async Task A_backlog_larger_than_a_batch_is_expired_in_one_run()
    {
        var time = new FakeTimeProvider(Start.AddYears(2));
        await using var api = WithClock(time, batchSize: 2);
        var client = await api.MerchantClientAsync();
        var payments = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            payments.Add((await client.CreatePaymentAsync()).Id);
        }

        time.Advance(Payment.AuthorizationLifetime);
        var expired = await RunJobAsync(api);

        expired.ShouldBeGreaterThanOrEqualTo(5);
        foreach (var id in payments)
        {
            (await client.GetPaymentAsync(id)).Status.ShouldBe(PaymentStatus.Expired);
        }
    }

    [Fact]
    public async Task Payments_that_keep_failing_do_not_block_the_ones_behind_them()
    {
        var time = new FakeTimeProvider(Start.AddYears(3));
        var failing = new FailingPayments();
        await using var api = WithClock(time, batchSize: 2).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => failing.Decorate(services)));
        var client = await api.MerchantClientAsync();
        var payments = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            payments.Add((await client.CreatePaymentAsync()).Id);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        // The two oldest fill the whole first page, and both fail.
        failing.Ids.UnionWith(payments.Take(2));
        time.Advance(Payment.AuthorizationLifetime);
        var expired = await RunJobAsync(api);

        expired.ShouldBeGreaterThanOrEqualTo(3);
        foreach (var id in payments.Take(2))
        {
            (await client.GetPaymentAsync(id)).Status.ShouldBe(PaymentStatus.Authorized);
        }

        foreach (var id in payments.Skip(2))
        {
            (await client.GetPaymentAsync(id)).Status.ShouldBe(PaymentStatus.Expired);
        }
    }

    private WebApplicationFactory<Program> WithClock(FakeTimeProvider time, int batchSize = 100) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("AuthorizationExpiry:BatchSize", batchSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time));
        });

    private static Task<int> RunJobAsync(WebApplicationFactory<Program> api) =>
        api.Services.GetRequiredService<AuthorizationExpiryJob>().RunOnceAsync(CancellationToken);

    // Loading these payments for an update fails, like a deadlock or a timeout that keeps coming back.
    private sealed class FailingPayments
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

            public Task<Payment?> FindForUpdateAsync(Guid merchantId, Guid paymentId, CancellationToken cancellationToken) =>
                failing.Contains(paymentId)
                    ? throw new TimeoutException("The database did not answer in time.")
                    : inner.FindForUpdateAsync(merchantId, paymentId, cancellationToken);

            public Task<IReadOnlyList<DueAuthorization>> FindAuthorizedBeforeAsync(
                DateTimeOffset authorizedBefore, DueAuthorization? after, int limit, CancellationToken cancellationToken) =>
                inner.FindAuthorizedBeforeAsync(authorizedBefore, after, limit, cancellationToken);
        }
    }
}
