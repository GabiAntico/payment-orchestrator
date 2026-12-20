using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Reconciliation;
using PaymentOrchestrator.Infrastructure.Persistence;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// Reconciliation reads whole days of every merchant. Each test has a year of its own, from 2032, which no
// other test uses, so its days hold only its own operations.
public class ReconciliationTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_difference_between_the_settlement_file_and_our_records_is_reported()
    {
        var day = new DateTimeOffset(2032, 5, 10, 10, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(day);
        await using var api = WithClock(time);
        var client = await api.MerchantClientAsync();

        // Both sides agree.
        var agreed = await client.CapturedPaymentAsync();
        (await RefundAsync(client, agreed.Id, 300)).EnsureSuccessStatusCode();

        // The processor captured an authorization the orchestrator has no payment for.
        var processor = api.Services.GetServices<IPaymentProcessor>().Single(candidate => candidate.Profile.Name == agreed.Processor);
        await processor.CaptureAsync(new PaymentOperationRequest(Guid.CreateVersion7(), new Money(1050, Currency.USD)), CancellationToken);

        // The processor lost a capture the orchestrator recorded, and settled another one for less.
        var lost = await client.CapturedPaymentAsync();
        var settledShort = await client.CapturedPaymentAsync();
        await ChangeProcessorRecordsAsync(api, lost.Id, settledShort.Id);

        time.SetUtcNow(new DateTimeOffset(day.Date.AddDays(1), TimeSpan.Zero) + ReconciliationService.Margin + TimeSpan.FromMinutes(1));
        (await RunJobAsync(api)).ShouldBeGreaterThanOrEqualTo(1);

        var run = await RunAsync(api, agreed.Processor!, DateOnly.FromDateTime(day.UtcDateTime));
        run.SettlementLines.ShouldBe(4);
        run.Matched.ShouldBe(2);
        run.Discrepancies.Select(found => (found.Kind, found.Operation, found.PaymentId)).OrderBy(found => found.Kind).ShouldBe(
        [
            (DiscrepancyKind.MissingInOurRecords, ReconciledOperation.Capture, (Guid?)null),
            (DiscrepancyKind.MissingInSettlement, ReconciledOperation.Capture, (Guid?)lost.Id),
            (DiscrepancyKind.AmountMismatch, ReconciledOperation.Capture, (Guid?)settledShort.Id),
        ]);
        var mismatch = run.Discrepancies.Single(found => found.Kind == DiscrepancyKind.AmountMismatch);
        (mismatch.ProcessorAmount, mismatch.OurAmount).ShouldBe((1000L, 1050L));
        run.Discrepancies.Where(found => found.PaymentId != null).ShouldAllBe(found => found.MerchantId != null);

        // Each day is reconciled once.
        (await RunJobAsync(api)).ShouldBe(0);
    }

    [Fact]
    public async Task The_demo_s_discrepancies_and_a_capture_that_lost_a_race_with_a_void_are_reported()
    {
        var day = new DateTimeOffset(2035, 5, 10, 10, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(day);
        await using var api = WithClock(time);
        var client = await api.MerchantClientAsync();
        var missing = await client.CapturedPaymentAsync(SimulatedProcessor.SettlementMissing);
        var wrongAmount = await client.CapturedPaymentAsync(SimulatedProcessor.SettlementAmountMismatch);
        var wrongFee = await client.CapturedPaymentAsync(SimulatedProcessor.SettlementFeeMismatch);

        // A capture and a void raced: both reached the processor, and the void saved first (D-020).
        var voided = await client.CreatePaymentAsync();
        (await client.PostAsync($"/api/v1/payments/{voided.Id}/void", null, CancellationToken)).EnsureSuccessStatusCode();
        var processor = api.Services.GetServices<IPaymentProcessor>().Single(candidate => candidate.Profile.Name == voided.Processor);
        await processor.CaptureAsync(new PaymentOperationRequest(await AuthorizationIdAsync(api, voided.Id), new Money(1050, Currency.USD)), CancellationToken);

        time.SetUtcNow(new DateTimeOffset(day.Date.AddDays(1), TimeSpan.Zero) + ReconciliationService.Margin + TimeSpan.FromMinutes(1));
        await RunJobAsync(api);

        var run = await RunAsync(api, voided.Processor!, DateOnly.FromDateTime(day.UtcDateTime));
        run.Matched.ShouldBe(0);
        run.Discrepancies.Select(found => (found.Kind, found.PaymentId, found.OurStatus)).OrderBy(found => found.Kind).ShouldBe(
        [
            (DiscrepancyKind.MissingInSettlement, (Guid?)missing.Id, (PaymentStatus?)null),
            (DiscrepancyKind.AmountMismatch, wrongAmount.Id, null),
            (DiscrepancyKind.FeeMismatch, wrongFee.Id, null),
            (DiscrepancyKind.StatusMismatch, voided.Id, PaymentStatus.Voided),
        ]);
        run.Discrepancies.ShouldAllBe(found => found.MerchantId != null);
    }

    [Fact]
    public async Task A_day_is_reconciled_only_once_it_ended_and_its_margin_passed()
    {
        var day = new DateTimeOffset(2033, 5, 10, 10, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(new DateTimeOffset(day.Date.AddDays(1), TimeSpan.Zero) + ReconciliationService.Margin - TimeSpan.FromMinutes(1));
        await using var api = WithClock(time);

        await RunJobAsync(api);
        (await RunsOfDayAsync(api, DateOnly.FromDateTime(day.UtcDateTime))).ShouldBe(0);

        time.Advance(TimeSpan.FromMinutes(2));
        await RunJobAsync(api);
        (await RunsOfDayAsync(api, DateOnly.FromDateTime(day.UtcDateTime))).ShouldBe(SimulatedProcessors.All.Count);
    }

    [Fact]
    public async Task Two_instances_reconciling_the_same_day_save_one_run()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2034, 5, 11, 12, 0, 0, TimeSpan.Zero));
        await using var api = WithClock(time);
        var due = new DueReconciliation("alpha", new DateOnly(2034, 5, 10));

        var saved = await Task.WhenAll(ReconcileAsync(api, due), ReconcileAsync(api, due));

        saved.Count(wasSaved => wasSaved).ShouldBe(1);
        (await RunsOfDayAsync(api, due.Day)).ShouldBe(1);
    }

    private WebApplicationFactory<Program> WithClock(FakeTimeProvider time) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time)));

    private static Task<int> RunJobAsync(WebApplicationFactory<Program> api) =>
        api.Services.GetRequiredService<ReconciliationJob>().RunOnceAsync(CancellationToken);

    private static async Task<bool> ReconcileAsync(WebApplicationFactory<Program> api, DueReconciliation due)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReconciliationService>().ReconcileAsync(due, CancellationToken);
    }

    private static async Task<ReconciliationRun> RunAsync(WebApplicationFactory<Program> api, string processor, DateOnly day)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<ReconciliationRun>()
            .Include(run => run.Discrepancies)
            .AsNoTracking()
            .SingleAsync(run => run.Processor == processor && run.Day == day, CancellationToken);
    }

    private static async Task<int> RunsOfDayAsync(WebApplicationFactory<Program> api, DateOnly day)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<ReconciliationRun>()
            .CountAsync(run => run.Day == day, CancellationToken);
    }

    private static async Task<Guid> AuthorizationIdAsync(WebApplicationFactory<Program> api, Guid paymentId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<Payment>()
            .Where(payment => payment.Id == paymentId)
            .Select(payment => payment.ProcessorReference)
            .SingleAsync(CancellationToken))!.Value;
    }

    // Changes the processor's side only: as if it lost one capture and settled another for 10.00.
    private static async Task ChangeProcessorRecordsAsync(WebApplicationFactory<Program> api, Guid lostPaymentId, Guid shortPaymentId)
    {
        var lost = await AuthorizationIdAsync(api, lostPaymentId);
        var settledShort = await AuthorizationIdAsync(api, shortPaymentId);
        await using var scope = api.Services.CreateAsyncScope();
        var operations = scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<SimulatorOperation>();
        await operations.Where(operation => operation.AuthorizationId == lost && operation.Kind == SimulatorOperationKind.Capture)
            .ExecuteDeleteAsync(CancellationToken);
        await operations.Where(operation => operation.AuthorizationId == settledShort && operation.Kind == SimulatorOperationKind.Capture)
            .ExecuteUpdateAsync(setters => setters.SetProperty(operation => operation.Amount, 1000), CancellationToken);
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
