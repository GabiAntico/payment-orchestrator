using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>Payments and idempotency keys against the real SQL Server schema created by the migrations.</summary>
public class PaymentPersistenceTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_payment_is_saved_and_read_back_with_its_money_and_status()
    {
        var merchantId = await RegisterMerchantAsync();
        var payment = Payment.Create(merchantId, new Money(1050, Currency.ARS), "tok_approved", Now);
        payment.Decline("insufficient_funds", Now.AddSeconds(1));
        await SaveAsync(scope => scope.GetRequiredService<IPaymentRepository>().Add(payment));

        await using var scope = factory.Services.CreateAsyncScope();
        var saved = (await scope.ServiceProvider.GetRequiredService<IPaymentRepository>()
            .FindAsync(merchantId, payment.Id, CancellationToken))!;

        saved.Amount.ShouldBe(new Money(1050, Currency.ARS));
        saved.RefundedAmount.ShouldBe(Money.Zero(Currency.ARS));
        saved.Status.ShouldBe(PaymentStatus.Declined);
        saved.StatusReason.ShouldBe("insufficient_funds");
        saved.UpdatedAt.ShouldBe(Now.AddSeconds(1));
    }

    [Fact]
    public async Task Another_merchant_cannot_find_the_payment()
    {
        var merchantId = await RegisterMerchantAsync();
        var otherMerchantId = await RegisterMerchantAsync();
        var payment = Payment.Create(merchantId, new Money(1050, Currency.USD), "tok_approved", Now);
        await SaveAsync(scope => scope.GetRequiredService<IPaymentRepository>().Add(payment));

        await using var scope = factory.Services.CreateAsyncScope();
        var found = await scope.ServiceProvider.GetRequiredService<IPaymentRepository>()
            .FindAsync(otherMerchantId, payment.Id, CancellationToken);

        found.ShouldBeNull();
    }

    [Fact]
    public async Task The_same_key_cannot_be_saved_twice_for_a_merchant()
    {
        var merchantId = await RegisterMerchantAsync();
        await SaveKeyAsync(merchantId, "order-1001");

        await Should.ThrowAsync<UniqueConstraintViolationException>(() => SaveKeyAsync(merchantId, "order-1001"));
    }

    [Fact]
    public async Task Keys_are_compared_exactly_and_per_merchant()
    {
        var merchantId = await RegisterMerchantAsync();
        await SaveKeyAsync(merchantId, "order-1001");

        await SaveKeyAsync(merchantId, "ORDER-1001");
        await SaveKeyAsync(await RegisterMerchantAsync(), "order-1001");

        await using var scope = factory.Services.CreateAsyncScope();
        var record = await scope.ServiceProvider.GetRequiredService<IIdempotencyRecordRepository>()
            .FindAsync(merchantId, "ORDER-1001", CancellationToken);
        record!.Key.ShouldBe("ORDER-1001");
    }

    [Fact]
    public async Task A_key_is_completed_only_once_even_by_concurrent_requests()
    {
        var merchantId = await RegisterMerchantAsync();
        await SaveKeyAsync(merchantId, "order-2002");
        await using var first = factory.Services.CreateAsyncScope();
        await using var second = factory.Services.CreateAsyncScope();
        var firstRecord = await FindForUpdateAsync(first, merchantId, "order-2002");
        var secondRecord = await FindForUpdateAsync(second, merchantId, "order-2002");

        firstRecord.Complete(Now);
        secondRecord.Complete(Now.AddSeconds(1));
        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken);

        await Should.ThrowAsync<ConcurrencyConflictException>(
            () => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken));
    }

    [Fact]
    public async Task Two_requests_cannot_both_change_the_same_payment()
    {
        var merchantId = await RegisterMerchantAsync();
        var payment = Payment.Create(merchantId, new Money(1050, Currency.USD), "tok_approved", Now);
        payment.Authorize(Now);
        await SaveAsync(scope => scope.GetRequiredService<IPaymentRepository>().Add(payment));
        await using var first = factory.Services.CreateAsyncScope();
        await using var second = factory.Services.CreateAsyncScope();
        var firstCopy = await FindPaymentForUpdateAsync(first, merchantId, payment.Id);
        var secondCopy = await FindPaymentForUpdateAsync(second, merchantId, payment.Id);

        firstCopy.Capture(Now.AddMinutes(1));
        secondCopy.Void(Now.AddMinutes(1));
        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken);

        await Should.ThrowAsync<ConcurrencyConflictException>(
            () => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken));
        await using var reader = factory.Services.CreateAsyncScope();
        (await FindPaymentForUpdateAsync(reader, merchantId, payment.Id)).Status.ShouldBe(PaymentStatus.Captured);
    }

    [Fact]
    public async Task Each_save_of_a_payment_allows_the_next_one()
    {
        var merchantId = await RegisterMerchantAsync();
        var payment = Payment.Create(merchantId, new Money(1050, Currency.USD), "tok_approved", Now);
        await SaveAsync(scope => scope.GetRequiredService<IPaymentRepository>().Add(payment));

        await using var scope = factory.Services.CreateAsyncScope();
        var tracked = await FindPaymentForUpdateAsync(scope, merchantId, payment.Id);
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        tracked.Authorize(Now);
        await unitOfWork.SaveChangesAsync(CancellationToken);
        tracked.Capture(Now);
        await unitOfWork.SaveChangesAsync(CancellationToken);

        tracked.Status.ShouldBe(PaymentStatus.Captured);
    }

    [Fact]
    public async Task Refunds_are_saved_and_loaded_with_their_payment()
    {
        var merchantId = await RegisterMerchantAsync();
        var payment = CapturedPayment(merchantId);
        await SaveAsync(scope => scope.GetRequiredService<IPaymentRepository>().Add(payment));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var tracked = await FindPaymentForUpdateAsync(scope, merchantId, payment.Id);
            tracked.Refund(new Money(300, Currency.USD), Now.AddDays(1));
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken);
        }

        await using var reader = factory.Services.CreateAsyncScope();
        var saved = (await reader.ServiceProvider.GetRequiredService<IPaymentRepository>()
            .FindAsync(merchantId, payment.Id, CancellationToken))!;
        saved.Status.ShouldBe(PaymentStatus.PartiallyRefunded);
        saved.RefundedAmount.ShouldBe(new Money(300, Currency.USD));
        saved.RefundableAmount.ShouldBe(new Money(750, Currency.USD));
        saved.Refunds.ShouldHaveSingleItem().Amount.ShouldBe(new Money(300, Currency.USD));
    }

    [Fact]
    public async Task Two_concurrent_refunds_cannot_add_up_to_more_than_the_captured_amount()
    {
        var merchantId = await RegisterMerchantAsync();
        var payment = CapturedPayment(merchantId);
        await SaveAsync(scope => scope.GetRequiredService<IPaymentRepository>().Add(payment));
        await using var first = factory.Services.CreateAsyncScope();
        await using var second = factory.Services.CreateAsyncScope();
        var firstCopy = await FindPaymentForUpdateAsync(first, merchantId, payment.Id);
        var secondCopy = await FindPaymentForUpdateAsync(second, merchantId, payment.Id);

        // Each one alone fits in the 10.50 captured; together they would not.
        firstCopy.Refund(new Money(600, Currency.USD), Now.AddDays(1));
        secondCopy.Refund(new Money(600, Currency.USD), Now.AddDays(1));
        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken);

        await Should.ThrowAsync<ConcurrencyConflictException>(
            () => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken));
        await using var reader = factory.Services.CreateAsyncScope();
        var saved = await FindPaymentForUpdateAsync(reader, merchantId, payment.Id);
        saved.RefundedAmount.ShouldBe(new Money(600, Currency.USD));
        saved.Refunds.Count.ShouldBe(1);
    }

    private static Payment CapturedPayment(Guid merchantId)
    {
        var payment = Payment.Create(merchantId, new Money(1050, Currency.USD), "tok_approved", Now);
        payment.Authorize(Now);
        payment.Capture(Now);
        return payment;
    }

    private static async Task<Payment> FindPaymentForUpdateAsync(AsyncServiceScope scope, Guid merchantId, Guid paymentId) =>
        (await scope.ServiceProvider.GetRequiredService<IPaymentRepository>()
            .FindForUpdateAsync(merchantId, paymentId, CancellationToken))!;

    private static async Task<IdempotencyRecord> FindForUpdateAsync(AsyncServiceScope scope, Guid merchantId, string key) =>
        (await scope.ServiceProvider.GetRequiredService<IIdempotencyRecordRepository>()
            .FindForUpdateAsync(merchantId, key, CancellationToken))!;

    private async Task<Guid> RegisterMerchantAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var registered = await scope.ServiceProvider.GetRequiredService<MerchantService>()
            .RegisterAsync("Persistence Store", CancellationToken);
        return registered.Merchant.Id;
    }

    private Task SaveKeyAsync(Guid merchantId, string key)
    {
        var payment = Payment.Create(merchantId, new Money(1050, Currency.USD), "tok_approved", Now);
        return SaveAsync(scope =>
        {
            scope.GetRequiredService<IPaymentRepository>().Add(payment);
            scope.GetRequiredService<IIdempotencyRecordRepository>()
                .Add(IdempotencyRecord.Start(merchantId, key, "a1b2", payment.Id, Now));
        });
    }

    private async Task SaveAsync(Action<IServiceProvider> addEntities)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        addEntities(scope.ServiceProvider);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken);
    }
}
