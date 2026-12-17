using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Merchants;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

/// <summary>A processor call that fails without an answer, as a real network call can.</summary>
public class ProcessorFailureTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_failed_processor_call_leaves_the_payment_unknown_and_the_key_usable()
    {
        await using var api = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IPaymentProcessor, FailingProcessor>()));
        var client = api.CreateClient();
        var registered = await (await client.PostAsJsonAsync(
                "/api/v1/merchants", new RegisterMerchantRequest("Failing Processor Store"), CancellationToken))
            .Content.ReadFromJsonAsync<RegisteredMerchantResponse>(CancellationToken);
        client.DefaultRequestHeaders.Add(ApiKeyAuthentication.HeaderName, registered!.ApiKey);
        var key = Guid.NewGuid().ToString();

        var first = await CreateAsync(client, key);
        var retry = await CreateAsync(client, key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var payment = (await first.Content.ReadFromJsonAsync<PaymentResponse>(Json, CancellationToken))!;
        payment.Status.ShouldBe(PaymentStatus.Unknown);
        payment.StatusReason.ShouldBe(PaymentService.ProcessorError);

        // The key is completed, not stuck in use: the retry gets the same payment, not a 409.
        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.GetValues(PaymentsController.IdempotentReplayedHeader).ShouldBe(["true"]);
        (await retry.Content.ReadFromJsonAsync<PaymentResponse>(Json, CancellationToken))!.Id.ShouldBe(payment.Id);
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments")
        {
            Content = JsonContent.Create(new CreatePaymentRequest(1050, Currency.USD, "tok_approved"), options: Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, key);

        return client.SendAsync(request, CancellationToken);
    }

    private sealed class FailingProcessor : IPaymentProcessor
    {
        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("The connection was reset after the request was sent.");
    }
}
