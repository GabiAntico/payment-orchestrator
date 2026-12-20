using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// A settlement file holds a whole day of a processor, every merchant's. The clock is set in 2031, a year
// no other test uses, so the day only has this test's operations.
public class SettlementFileTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Day = new(2031, 3, 10, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_day_s_file_has_its_captures_and_refunds_with_their_fees()
    {
        var time = new FakeTimeProvider(Day);
        await using var api = WithClock(time);
        var client = await api.MerchantClientAsync();
        var captured = await client.CapturedPaymentAsync();
        (await RefundAsync(client, captured.Id, 300)).EnsureSuccessStatusCode();
        var voided = await client.CreatePaymentAsync();
        (await client.PostAsync($"/api/v1/payments/{voided.Id}/void", null, CancellationToken)).EnsureSuccessStatusCode();
        time.Advance(TimeSpan.FromDays(1));
        var nextDay = await client.CapturedPaymentAsync();

        var response = await api.CreateClient().GetAsync($"/simulator/{captured.Processor}/settlements/2031-03-10", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/csv");
        var lines = SettlementFile.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        var authorization = await AuthorizationIdAsync(api, captured.Id);
        var fee = SimulatedProcessors.All.Single(profile => profile.Name == captured.Processor).Fee(new Money(1050, Currency.USD)).Amount;
        lines.Select(line => (line.AuthorizationId, line.Type, line.Amount, line.Currency, line.Fee)).ShouldBe(
        [
            (authorization, SettlementLineType.Capture, 1050L, Currency.USD, fee),
            (authorization, SettlementLineType.Refund, 300L, Currency.USD, 0L),
        ]);
        lines.ShouldAllBe(line => line.SettledAt == Day);

        // Voids move no money; the next day has its own file.
        var notSettled = new[] { await AuthorizationIdAsync(api, voided.Id), await AuthorizationIdAsync(api, nextDay.Id) };
        lines.ShouldNotContain(line => notSettled.Contains(line.AuthorizationId));
    }

    [Fact]
    public async Task A_settlement_test_token_makes_the_processor_settle_its_capture_wrong()
    {
        await using var api = WithClock(new FakeTimeProvider(new DateTimeOffset(2031, 4, 10, 10, 0, 0, TimeSpan.Zero)));
        var client = await api.MerchantClientAsync();
        var missing = await client.CapturedPaymentAsync(SimulatedProcessor.SettlementMissing);
        var wrongAmount = await client.CapturedPaymentAsync(SimulatedProcessor.SettlementAmountMismatch);
        var wrongFee = await client.CapturedPaymentAsync(SimulatedProcessor.SettlementFeeMismatch);
        (await RefundAsync(client, missing.Id, 300)).EnsureSuccessStatusCode();
        new[] { missing, wrongAmount, wrongFee }.Select(payment => payment.Processor).Distinct().ShouldHaveSingleItem();

        var file = await api.CreateClient().GetStringAsync($"/simulator/{missing.Processor}/settlements/2031-04-10", CancellationToken);

        var profile = SimulatedProcessors.All.Single(candidate => candidate.Name == missing.Processor);
        long Fee(long amount) => profile.Fee(new Money(amount, Currency.USD)).Amount;
        SettlementFile.Parse(file).Select(line => (line.AuthorizationId, line.Type, line.Amount, line.Fee)).ShouldBe(
            [
                (await AuthorizationIdAsync(api, wrongAmount.Id), SettlementLineType.Capture, 1150L, Fee(1150)),
                (await AuthorizationIdAsync(api, wrongFee.Id), SettlementLineType.Capture, 1050L, Fee(1050) + 100),

                // The capture left out of the file; its refund is settled right.
                (await AuthorizationIdAsync(api, missing.Id), SettlementLineType.Refund, 300L, 0L),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public async Task An_unknown_processor_or_day_is_refused()
    {
        using var client = factory.CreateClient();

        (await client.GetAsync("/simulator/zulu/settlements/2031-03-10", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync("/simulator/alpha/settlements/10-03-2031", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private WebApplicationFactory<Program> WithClock(FakeTimeProvider time) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time)));

    private static async Task<Guid> AuthorizationIdAsync(WebApplicationFactory<Program> api, Guid paymentId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<Payment>()
            .Where(payment => payment.Id == paymentId)
            .Select(payment => payment.ProcessorReference)
            .SingleAsync(CancellationToken))!.Value;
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
}
