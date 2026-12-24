using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The list is ordered by creation time, so the tests set the clock: 2037, a year no other test class uses.
public class PaymentListTests(ApiFactory factory)
{
    private const string Payments = "/api/v1/payments";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_merchant_lists_only_its_own_payments_newest_first()
    {
        var (api, time) = WithClock(new DateTimeOffset(2037, 1, 10, 10, 0, 0, TimeSpan.Zero));
        await using var _ = api;
        var merchant = await api.MerchantClientAsync();
        var other = await api.MerchantClientAsync();
        var authorized = await merchant.CreatePaymentAsync();
        time.Advance(TimeSpan.FromMinutes(1));
        var declined = await merchant.CreatePaymentAsync(SimulatedProcessor.DeclinedInsufficientFunds);
        time.Advance(TimeSpan.FromMinutes(1));
        var refunded = await merchant.CapturedPaymentAsync();
        (await RefundAsync(merchant, refunded.Id, 300)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var othersPayment = await other.CreatePaymentAsync();

        var page = await (await merchant.GetAsync(Payments, CancellationToken)).ReadAsync<PaymentPage>();

        page.NextAfter.ShouldBeNull();
        page.Items.Select(item => item.Id).ShouldBe([refunded.Id, declined.Id, authorized.Id]);

        // Each item is the payment as its detail shows it, without the attempts.
        foreach (var item in page.Items)
        {
            var detail = await merchant.GetPaymentAsync(item.Id);
            item.ShouldBe(new PaymentSummaryResponse(
                detail.Id,
                detail.Reference,
                detail.Amount,
                detail.Currency,
                detail.Status,
                detail.StatusReason,
                detail.Processor,
                detail.RefundedAmount,
                detail.CreatedAt,
                detail.UpdatedAt));
        }

        var first = page.Items[0];
        (first.Status, first.Amount, first.RefundedAmount).ShouldBe((PaymentStatus.PartiallyRefunded, 1050L, 300L));
        page.Items[1].Status.ShouldBe(PaymentStatus.Declined);
        page.Items[1].StatusReason.ShouldNotBeNull();

        var others = await (await other.GetAsync(Payments, CancellationToken)).ReadAsync<PaymentPage>();
        others.Items.ShouldHaveSingleItem().Id.ShouldBe(othersPayment.Id);
    }

    [Fact]
    public async Task Payments_can_be_filtered_and_paged()
    {
        var (api, time) = WithClock(new DateTimeOffset(2037, 2, 10, 23, 0, 0, TimeSpan.Zero));
        await using var _ = api;
        var merchant = await api.MerchantClientAsync();
        var firstDay = await merchant.CreatePaymentAsync();
        time.Advance(TimeSpan.FromHours(2));
        var declined = await merchant.CreatePaymentAsync(SimulatedProcessor.DeclinedCardBlocked);
        time.Advance(TimeSpan.FromMinutes(1));
        await merchant.CreatePaymentAsync();
        time.Advance(TimeSpan.FromMinutes(1));
        await merchant.CreatePaymentAsync();
        var all = await ListAsync(merchant, string.Empty);
        all.Items.Count.ShouldBe(4);

        (await ListAsync(merchant, "?status=Declined")).Items.ShouldHaveSingleItem().Id.ShouldBe(declined.Id);
        (await ListAsync(merchant, "?status=Captured")).Items.ShouldBeEmpty();

        // Days of creation, UTC: 2037-02-10 23:00 is the first day; the rest are the next one.
        (await ListAsync(merchant, "?to=2037-02-10")).Items.ShouldHaveSingleItem().Id.ShouldBe(firstDay.Id);
        (await ListAsync(merchant, "?from=2037-02-11&to=2037-02-11")).Items.Count.ShouldBe(3);
        (await ListAsync(merchant, "?from=2037-02-12")).Items.ShouldBeEmpty();
        (await ListAsync(merchant, "?from=0001-01-01&to=9999-12-31")).Items.Count.ShouldBe(4);

        (await ListAsync(merchant, $"?processor={firstDay.Processor}")).Items.Count.ShouldBe(4);
        (await ListAsync(merchant, "?processor=zulu")).Items.ShouldBeEmpty();

        // Two pages of two, with a filter: the same payments, in the same order.
        var fromSecondDay = await ListAsync(merchant, "?from=2037-02-11");
        var first = await ListAsync(merchant, "?from=2037-02-11&limit=2");
        first.NextAfter.ShouldBe(first.Items[^1].Id);
        var second = await ListAsync(merchant, $"?from=2037-02-11&limit=2&after={first.NextAfter}");
        second.NextAfter.ShouldBeNull();
        first.Items.Concat(second.Items).Select(item => item.Id).ShouldBe(fromSecondDay.Items.Select(item => item.Id));

        // A page of exactly what is left has no next page.
        (await ListAsync(merchant, "?limit=4")).NextAfter.ShouldBeNull();
    }

    [Fact]
    public async Task Another_merchants_payment_is_no_cursor()
    {
        var merchant = await factory.MerchantClientAsync();
        var other = await factory.MerchantClientAsync();
        await merchant.CreatePaymentAsync();
        var othersPayment = await other.CreatePaymentAsync();

        (await ListAsync(merchant, $"?after={othersPayment.Id}")).Items.ShouldBeEmpty();
        (await ListAsync(merchant, $"?after={Guid.CreateVersion7()}")).Items.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("?from=2037-03-11&to=2037-03-10")]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    [InlineData("?status=Settled")]
    [InlineData("?from=2037-13-01")]
    [InlineData("?after=not-an-id")]
    public async Task A_wrong_filter_is_refused(string query)
    {
        var merchant = await factory.MerchantClientAsync();

        (await merchant.GetAsync(Payments + query, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_list_needs_an_api_key()
    {
        using var anonymous = factory.CreateClient();

        (await anonymous.GetAsync(Payments, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<PaymentPage> ListAsync(HttpClient merchant, string query)
    {
        var response = await merchant.GetAsync(Payments + query, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadAsync<PaymentPage>();
    }

    private static Task<HttpResponseMessage> RefundAsync(HttpClient client, Guid paymentId, long amount)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Payments}/{paymentId}/refunds")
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
