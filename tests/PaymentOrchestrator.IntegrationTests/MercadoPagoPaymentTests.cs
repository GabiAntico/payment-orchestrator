using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Processors.MercadoPago;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// A payment's whole life at Mercado Pago (D-058), against a small imitation of its Orders API.
public class MercadoPagoPaymentTests(ApiFactory factory)
{
    private static readonly string Token = "mp:visa:" + new string('a', 32);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_payment_is_authorized_captured_and_refunded_in_two_parts()
    {
        using var mercadoPago = new FakeMercadoPago();
        await using var api = WithMercadoPago(mercadoPago);
        var client = await api.MerchantClientAsync();

        var payment = await client.CreatePaymentAsync(Token, Currency.ARS);
        (await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken)).EnsureSuccessStatusCode();
        (await RefundAsync(client, payment.Id, 300, "first")).EnsureSuccessStatusCode();

        // The second refund's answer is lost: nothing is saved, and trying again with its key does not refund twice.
        mercadoPago.LoseNextAnswer = true;
        (await RefundAsync(client, payment.Id, 750, "second")).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await RefundAsync(client, payment.Id, 750, "second")).EnsureSuccessStatusCode();

        payment.Processor.ShouldBe("mercadopago");
        payment.Status.ShouldBe(PaymentStatus.Authorized);
        payment.AuthorizationExpiresAt.ShouldBe(payment.AuthorizedAt!.Value.AddDays(5));
        payment.Attempts.ShouldHaveSingleItem().ProcessorPaymentId.ShouldBe(mercadoPago.Orders.Values.Single().Id);
        (await client.GetPaymentAsync(payment.Id)).Status.ShouldBe(PaymentStatus.Refunded);
        mercadoPago.Orders.Values.Single().Refunds.ShouldBe([3.00m, 7.50m]);
    }

    [Fact]
    public async Task A_voided_payment_releases_the_order()
    {
        using var mercadoPago = new FakeMercadoPago();
        await using var api = WithMercadoPago(mercadoPago);
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync(Token, Currency.ARS);

        (await client.PostAsync($"/api/v1/payments/{payment.Id}/void", null, CancellationToken)).EnsureSuccessStatusCode();

        mercadoPago.Orders.Values.Single().Status.ShouldBe("canceled");
    }

    [Fact]
    public async Task An_authorization_whose_answer_was_lost_is_found_by_the_status_query()
    {
        // A year no other test uses: the job looks at every merchant's payments.
        var time = new FakeTimeProvider(new DateTimeOffset(2007, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var mercadoPago = new FakeMercadoPago { LoseNextAnswer = true };
        await using var api = WithMercadoPago(mercadoPago, time);
        var client = await api.MerchantClientAsync();
        var payment = await client.CreatePaymentAsync(Token, Currency.ARS);
        payment.Status.ShouldBe(PaymentStatus.Unknown);

        time.Advance(PaymentService.ResolveUnknownAfter);
        await api.Services.GetRequiredService<UnknownPaymentResolutionJob>().RunOnceAsync(CancellationToken);
        (await client.PostAsync($"/api/v1/payments/{payment.Id}/capture", null, CancellationToken)).EnsureSuccessStatusCode();

        var resolved = await client.GetPaymentAsync(payment.Id);
        resolved.Status.ShouldBe(PaymentStatus.Captured);
        var order = mercadoPago.Orders.Values.ShouldHaveSingleItem();
        resolved.Attempts.ShouldHaveSingleItem().ProcessorPaymentId.ShouldBe(order.Id);
        order.Status.ShouldBe("processed");
    }

    [Fact]
    public async Task Reconciliation_leaves_it_out()
    {
        using var mercadoPago = new FakeMercadoPago();
        await using var api = WithMercadoPago(mercadoPago);
        await using var scope = api.Services.CreateAsyncScope();

        var due = await scope.ServiceProvider.GetRequiredService<ReconciliationService>()
            .FindDueAsync(after: null, batchSize: 100, lookbackDays: 2, CancellationToken);

        due.Select(day => day.Processor).ShouldNotContain("mercadopago");
        scope.ServiceProvider.GetRequiredService<ProcessorRouter>().Find("mercadopago").ShouldNotBeNull();
    }

    private WebApplicationFactory<Program> WithMercadoPago(FakeMercadoPago mercadoPago, TimeProvider? time = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IPaymentProcessor>(new MercadoPagoProcessor(
                new MercadoPagoOrders("test-access-token", mercadoPago), NullLogger<MercadoPagoProcessor>.Instance));
            if (time is not null)
            {
                services.AddSingleton(time);
            }
        }));

    private static async Task<HttpResponseMessage> RefundAsync(HttpClient client, Guid paymentId, long amount, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{paymentId}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(amount, Currency.ARS), options: PaymentApi.Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, key);
        return await client.SendAsync(request, CancellationToken);
    }

    private sealed class FakeOrder(string id, string reference, decimal amount)
    {
        public string Id => id;

        public string Reference => reference;

        public decimal Amount => amount;

        public string Status { get; set; } = "action_required";

        public string Detail { get; set; } = "waiting_capture";

        public List<decimal> Refunds { get; } = [];
    }

    // Approves every card. Like the real one, it refuses a key it has seen instead of repeating its answer.
    private sealed class FakeMercadoPago : HttpMessageHandler
    {
        private readonly HashSet<string> keys = [];

        public ConcurrentDictionary<string, FakeOrder> Orders { get; } = new();

        /// <summary>Does the next change, but the connection is cut before the answer.</summary>
        public bool LoseNextAnswer { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries); // v1, orders, id, operation
            if (request.Method == HttpMethod.Get)
            {
                return path.Length == 3
                    ? Answer(HttpStatusCode.OK, Json(Orders[path[2]]))
                    : Answer(HttpStatusCode.OK, new { data = Orders.Values.Where(order => request.RequestUri.Query.Contains(order.Reference)).Select(Json) });
            }

            if (!keys.Add(request.Headers.GetValues("X-Idempotency-Key").Single()))
            {
                return Refuse("idempotency_key_already_used");
            }

            var body = request.Content is null ? default : await request.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var answer = path.Length == 2 ? Create(body) : Change(Orders[path[2]], path[3], body);
            if (LoseNextAnswer)
            {
                LoseNextAnswer = false;
                throw new HttpRequestException(HttpRequestError.ResponseEnded);
            }

            return answer;
        }

        private HttpResponseMessage Create(JsonElement body)
        {
            var order = new FakeOrder(
                $"ORD{Guid.NewGuid():N}", body.GetProperty("external_reference").GetString()!, Amount(body.GetProperty("total_amount")));
            Orders[order.Id] = order;
            return Answer(HttpStatusCode.Created, Json(order));
        }

        private static HttpResponseMessage Change(FakeOrder order, string operation, JsonElement body)
        {
            switch (operation)
            {
                case "capture" when order.Detail == "waiting_capture":
                    (order.Status, order.Detail) = ("processed", "accredited");
                    break;
                case "cancel" when order.Detail == "waiting_capture":
                    (order.Status, order.Detail) = ("canceled", "canceled");
                    break;
                case "refund" when order.Status == "processed":
                    order.Refunds.Add(body.ValueKind == JsonValueKind.Object
                        ? Amount(body.GetProperty("transactions")[0].GetProperty("amount"))
                        : order.Amount);
                    (order.Status, order.Detail) = order.Refunds.Sum() == order.Amount ? ("refunded", "refunded") : ("processed", "partially_refunded");
                    break;
                default:
                    return Refuse($"cannot_{operation}_order");
            }

            return Answer(HttpStatusCode.OK, Json(order));
        }

        private static object Json(FakeOrder order) => new
        {
            id = order.Id,
            external_reference = order.Reference,
            total_amount = Text(order.Amount),
            status = order.Status,
            status_detail = order.Detail,
            transactions = new
            {
                payments = new[] { new { id = "PAY" + order.Id, amount = Text(order.Amount), status = order.Status, status_detail = order.Detail } },
                refunds = order.Refunds.Select(amount => new { id = "REF", amount = Text(amount), status = "processed" }),
            },
        };

        private static decimal Amount(JsonElement text) => decimal.Parse(text.GetString()!, CultureInfo.InvariantCulture);

        private static string Text(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

        private static HttpResponseMessage Refuse(string code) => Answer(HttpStatusCode.Conflict, new { errors = new[] { new { code } } });

        private static HttpResponseMessage Answer(HttpStatusCode status, object body) => new(status) { Content = JsonContent.Create(body) };
    }
}
