using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Api.Reconciliation;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Reconciliation;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// Reconciliation reads whole days, and a day is reconciled once. The tests use 2036, a year no other test
// class uses, and each test days of its own month.
public class ReconciliationApiTests(ApiFactory factory)
{
    private const string Discrepancies = "/api/v1/reconciliation/discrepancies";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_merchant_sees_only_its_own_discrepancies_newest_day_first()
    {
        var day = new DateTimeOffset(2036, 5, 10, 10, 0, 0, TimeSpan.Zero);
        var (api, time) = WithClock(day);
        await using var _ = api;
        var merchant = await api.MerchantClientAsync();
        var other = await api.MerchantClientAsync();
        var wrongFee = await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementFeeMismatch);
        var othersWrongFee = await other.CapturedPaymentAsync(SimulatedProcessor.SettlementFeeMismatch);
        time.Advance(TimeSpan.FromDays(1));
        var missing = await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementMissing);
        var wrongAmount = await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementAmountMismatch);
        await ReconcileUpToAsync(api, time, day.AddDays(1));

        var page = await (await merchant.GetAsync(Discrepancies, CancellationToken)).ReadAsync<DiscrepancyPage>();

        page.NextAfter.ShouldBeNull();
        page.Items.Select(item => item.Day).ShouldBe([new DateOnly(2036, 5, 11), new DateOnly(2036, 5, 11), new DateOnly(2036, 5, 10)]);
        page.Items.Select(item => (item.PaymentId, item.Kind)).ShouldBe(
            [
                (missing.Id, DiscrepancyKind.MissingInSettlement),
                (wrongAmount.Id, DiscrepancyKind.AmountMismatch),
                (wrongFee.Id, DiscrepancyKind.FeeMismatch),
            ],
            ignoreOrder: true);

        var fee = page.Items.Single(item => item.Kind == DiscrepancyKind.FeeMismatch);
        fee.Processor.ShouldBe(wrongFee.Processor);
        fee.Operation.ShouldBe(ReconciledOperation.Capture);
        fee.ProcessorFee.ShouldBe(fee.ExpectedFee + SimulatedSettlementFiles.FaultAmount);
        (fee.ProcessorAmount, fee.OurAmount).ShouldBe((1050L, 1050L));

        // The other merchant's discrepancy is only its own.
        var others = await (await other.GetAsync(Discrepancies, CancellationToken)).ReadAsync<DiscrepancyPage>();
        others.Items.ShouldHaveSingleItem().PaymentId.ShouldBe(othersWrongFee.Id);
        (await other.GetAsync($"{Discrepancies}/{fee.Id}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var one = await (await merchant.GetAsync($"{Discrepancies}/{fee.Id}", CancellationToken)).ReadAsync<DiscrepancyResponse>();
        one.ShouldBe(fee);
    }

    [Fact]
    public async Task Discrepancies_can_be_filtered_and_paged()
    {
        var day = new DateTimeOffset(2036, 6, 10, 10, 0, 0, TimeSpan.Zero);
        var (api, time) = WithClock(day);
        await using var _ = api;
        var merchant = await api.MerchantClientAsync();
        await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementMissing);
        time.Advance(TimeSpan.FromDays(1));
        await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementMissing);
        await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementFeeMismatch);
        await ReconcileUpToAsync(api, time, day.AddDays(1));
        var all = await (await merchant.GetAsync(Discrepancies, CancellationToken)).ReadAsync<DiscrepancyPage>();
        all.Items.Count.ShouldBe(3);

        var missing = await (await merchant.GetAsync($"{Discrepancies}?kind=MissingInSettlement", CancellationToken)).ReadAsync<DiscrepancyPage>();
        missing.Items.Count.ShouldBe(2);
        missing.Items.ShouldAllBe(item => item.Kind == DiscrepancyKind.MissingInSettlement);

        var secondDay = await (await merchant.GetAsync($"{Discrepancies}?from=2036-06-11&to=2036-06-11", CancellationToken)).ReadAsync<DiscrepancyPage>();
        secondDay.Items.Count.ShouldBe(2);
        (await (await merchant.GetAsync($"{Discrepancies}?processor=zulu", CancellationToken)).ReadAsync<DiscrepancyPage>()).Items.ShouldBeEmpty();

        // Two pages of two: the same discrepancies, in the same order.
        var first = await (await merchant.GetAsync($"{Discrepancies}?limit=2", CancellationToken)).ReadAsync<DiscrepancyPage>();
        first.NextAfter.ShouldBe(first.Items[^1].Id);
        var second = await (await merchant.GetAsync($"{Discrepancies}?limit=2&after={first.NextAfter}", CancellationToken)).ReadAsync<DiscrepancyPage>();
        second.NextAfter.ShouldBeNull();
        first.Items.Concat(second.Items).Select(item => item.Id).ShouldBe(all.Items.Select(item => item.Id));
    }

    [Theory]
    [InlineData("?from=2036-06-11&to=2036-06-10")]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    [InlineData("?kind=Unknown")]
    [InlineData("?from=2036-13-01")]
    public async Task A_wrong_filter_is_refused(string query)
    {
        var merchant = await factory.MerchantClientAsync();

        (await merchant.GetAsync(Discrepancies + query, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Discrepancies_need_an_api_key()
    {
        using var anonymous = factory.CreateClient();

        (await anonymous.GetAsync(Discrepancies, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync($"{Discrepancies}/{Guid.CreateVersion7()}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private (WebApplicationFactory<Program> Api, FakeTimeProvider Time) WithClock(DateTimeOffset now)
    {
        var time = new FakeTimeProvider(now);
        return (factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time))), time);
    }

    // Moves the clock to when the last day is due, and runs the reconciliation job.
    private static async Task ReconcileUpToAsync(WebApplicationFactory<Program> api, FakeTimeProvider time, DateTimeOffset lastDay)
    {
        time.SetUtcNow(new DateTimeOffset(lastDay.Date.AddDays(1), TimeSpan.Zero) + ReconciliationService.Margin + TimeSpan.FromMinutes(1));
        await api.Services.GetRequiredService<ReconciliationJob>().RunOnceAsync(CancellationToken);
    }
}
