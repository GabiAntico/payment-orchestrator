using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Api.Overview;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The overview counts payments by their day of creation, and a settlement day is reconciled once, so the tests set
// the clock: 2040, a year no other test class uses, and each test a month of its own (D-048).
public class OverviewTests(ApiFactory factory)
{
    private const string Path = "/api/v1/overview";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_counts_the_merchants_payments_of_the_days_asked_by_status_and_their_money_by_currency()
    {
        var (api, time) = WithClock(new DateTimeOffset(2040, 1, 10, 12, 0, 0, TimeSpan.Zero));
        await using var _ = api;
        var merchant = await api.MerchantClientAsync();
        await merchant.CapturedPaymentAsync();
        var refunded = await merchant.CapturedPaymentAsync();
        (await RefundAsync(merchant, refunded.Id, 300)).StatusCode.ShouldBe(HttpStatusCode.Created);
        await merchant.CreatePaymentAsync();
        await merchant.CreatePaymentAsync(currency: Currency.ARS);
        await merchant.CreatePaymentAsync(SimulatedProcessor.DeclinedInsufficientFunds);
        await merchant.CreatePaymentAsync(SimulatedProcessor.Timeout);
        var voided = await merchant.CreatePaymentAsync();
        (await merchant.PostAsync($"/api/v1/payments/{voided.Id}/void", null, CancellationToken)).EnsureSuccessStatusCode();
        await (await api.MerchantClientAsync()).CreatePaymentAsync();  // Another merchant's.
        time.Advance(TimeSpan.FromDays(1));
        await merchant.CreatePaymentAsync();                           // The next day.

        var overview = await OverviewAsync(merchant, "?from=2040-01-10&to=2040-01-10");

        (overview.From, overview.To, overview.Payments).ShouldBe((new DateOnly(2040, 1, 10), new DateOnly(2040, 1, 10), 7L));
        overview.Statuses.Where(status => status.Count > 0).Select(status => $"{status.Status}:{status.Count}").ShouldBe(
            ["Authorized:2", "Declined:1", "Unknown:1", "Captured:1", "Voided:1", "PartiallyRefunded:1"]);
        overview.ApprovalRate.ShouldBe(0.8333m);  // 5 of 6: the timed-out one has no answer yet.
        overview.Volumes.ShouldBe(
        [
            new CurrencyVolumeResponse(Currency.ARS, Held: 1050, Captured: 0, Refunded: 0),
            new CurrencyVolumeResponse(Currency.USD, Held: 1050, Captured: 2100, Refunded: 300),
        ]);
        overview.Discrepancies.ShouldBe(0);

        (await OverviewAsync(merchant, "?from=2040-01-10&to=2040-01-11")).Payments.ShouldBe(8);
        (await OverviewAsync(merchant, "?from=2040-01-11&to=2040-01-11")).Payments.ShouldBe(1);
    }

    [Fact]
    public async Task It_counts_the_discrepancies_of_the_settlement_days_asked()
    {
        var day = new DateTimeOffset(2040, 2, 10, 12, 0, 0, TimeSpan.Zero);
        var (api, time) = WithClock(day);
        await using var _ = api;
        var merchant = await api.MerchantClientAsync();
        await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementMissing);
        await merchant.CapturedPaymentAsync(SimulatedProcessor.SettlementFeeMismatch);
        await (await api.MerchantClientAsync()).CapturedPaymentAsync(SimulatedProcessor.SettlementMissing);  // Another merchant's.
        time.SetUtcNow(new DateTimeOffset(day.Date.AddDays(1), TimeSpan.Zero) + ReconciliationService.Margin + TimeSpan.FromMinutes(1));
        await api.Services.GetRequiredService<ReconciliationJob>().RunOnceAsync(CancellationToken);

        (await OverviewAsync(merchant, "?from=2040-02-10&to=2040-02-10")).Discrepancies.ShouldBe(2);
        (await OverviewAsync(merchant, "?from=2040-02-11&to=2040-02-11")).Discrepancies.ShouldBe(0);
    }

    [Fact]
    public async Task By_default_it_covers_the_last_seven_days_today_included()
    {
        var (api, _) = WithClock(new DateTimeOffset(2040, 3, 10, 23, 0, 0, TimeSpan.Zero));
        await using var __ = api;
        var merchant = await api.MerchantClientAsync();

        var overview = await OverviewAsync(merchant, string.Empty);

        (overview.From, overview.To).ShouldBe((new DateOnly(2040, 3, 4), new DateOnly(2040, 3, 10)));
        (overview.Payments, overview.ApprovalRate, overview.Volumes.Count).ShouldBe((0L, null, 0));
        overview.Statuses.ShouldAllBe(status => status.Count == 0);
    }

    [Theory]
    [InlineData("?from=2040-01-11&to=2040-01-10")]
    [InlineData("?from=2040-01-01&to=2040-04-02")]  // 93 days.
    [InlineData("?from=yesterday")]
    public async Task A_period_backwards_too_long_or_not_made_of_dates_is_refused(string query)
    {
        var merchant = await factory.MerchantClientAsync();

        var response = await merchant.GetAsync(Path + query, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task It_needs_a_merchant()
    {
        (await factory.CreateClient().GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<OverviewResponse> OverviewAsync(HttpClient merchant, string query)
    {
        var response = await merchant.GetAsync(Path + query, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadAsync<OverviewResponse>();
    }

    private static Task<HttpResponseMessage> RefundAsync(HttpClient client, Guid paymentId, long amount)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{paymentId}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(amount, Currency.USD), options: PaymentApi.Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        return client.SendAsync(request, CancellationToken);
    }

    private (WebApplicationFactory<Program> Api, FakeTimeProvider Time) WithClock(DateTimeOffset now)
    {
        var time = new FakeTimeProvider(now);
        return (factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time))), time);
    }
}
