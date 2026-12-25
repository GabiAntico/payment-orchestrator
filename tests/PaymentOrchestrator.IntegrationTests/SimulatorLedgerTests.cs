using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The simulated processors keep their own records (D-032): what they did, apart from what the
// orchestrator saved.
public class SimulatorLedgerTests(ApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_operation_the_processor_did_is_in_its_records_once()
    {
        var client = await factory.MerchantClientAsync();
        var payment = await client.CapturedPaymentAsync();
        var key = Guid.NewGuid().ToString();
        (await RefundAsync(client, payment.Id, 300, key)).EnsureSuccessStatusCode();
        (await RefundAsync(client, payment.Id, 300, key)).EnsureSuccessStatusCode();
        (await RefundAsync(client, payment.Id, 200)).EnsureSuccessStatusCode();

        var authorizationId = await AuthorizationIdAsync(payment.Id);
        var operations = await OperationsAsync(authorizationId);

        operations.Select(operation => operation.Kind).Order().ShouldBe(
            [SimulatorOperationKind.Authorization, SimulatorOperationKind.Capture, SimulatorOperationKind.Refund, SimulatorOperationKind.Refund]);
        operations.ShouldAllBe(operation => operation.Processor == payment.Processor && operation.Currency == Currency.USD);
        operations.Where(operation => operation.Kind == SimulatorOperationKind.Refund).Select(operation => operation.Amount).Order().ShouldBe([200L, 300L]);
        operations.Single(operation => operation.Kind == SimulatorOperationKind.Capture).Amount.ShouldBe(1050);
    }

    [Fact]
    public async Task A_repeated_request_to_the_processor_is_one_operation()
    {
        var processor = factory.Services.GetServices<IPaymentProcessor>().First();
        var authorizationId = Guid.CreateVersion7();
        var request = new PaymentOperationRequest(authorizationId, new Money(500, Currency.USD));

        await Task.WhenAll(processor.CaptureAsync(request, CancellationToken), processor.CaptureAsync(request, CancellationToken));
        await processor.CaptureAsync(request, CancellationToken);

        (await OperationsAsync(authorizationId)).ShouldHaveSingleItem().Kind.ShouldBe(SimulatorOperationKind.Capture);
    }

    [Fact]
    public async Task A_declined_authorization_is_recorded_with_its_reason()
    {
        var processor = factory.Services.GetServices<IPaymentProcessor>().First();
        var attemptId = Guid.CreateVersion7();

        await processor.AuthorizeAsync(
            new AuthorizationRequest(attemptId, new Money(500, Currency.USD), SimulatedProcessor.DeclinedCardBlocked), CancellationToken);

        (await processor.GetAuthorizationAsync(new(attemptId, null, default), CancellationToken))
            .ShouldBe(new AuthorizationStatusResult(AuthorizationStatus.Declined, "card_blocked"));
        (await processor.GetAuthorizationAsync(new(Guid.CreateVersion7(), null, default), CancellationToken)).Status.ShouldBe(AuthorizationStatus.NotFound);
    }

    private async Task<Guid> AuthorizationIdAsync(Guid paymentId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<Payment>()
            .Where(payment => payment.Id == paymentId)
            .Select(payment => payment.ProcessorReference)
            .SingleAsync(CancellationToken))!.Value;
    }

    private async Task<List<SimulatorOperation>> OperationsAsync(Guid authorizationId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<SimulatorOperation>()
            .AsNoTracking()
            .Where(operation => operation.AuthorizationId == authorizationId)
            .ToListAsync(CancellationToken);
    }

    private static Task<HttpResponseMessage> RefundAsync(HttpClient client, Guid paymentId, long amount, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{paymentId}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(amount, Currency.USD), options: PaymentApi.Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, key ?? Guid.NewGuid().ToString());
        return client.SendAsync(request, CancellationToken);
    }
}
