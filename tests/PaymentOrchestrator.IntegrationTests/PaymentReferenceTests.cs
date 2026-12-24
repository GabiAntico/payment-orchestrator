using System.Net;
using System.Net.Http.Json;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The merchant's own id for what is paid, such as an order number (D-054).
public class PaymentReferenceTests(ApiFactory api)
{
    private const string Payments = "/api/v1/payments";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_payment_keeps_its_reference_and_its_events_name_it()
    {
        var merchant = await api.MerchantClientAsync();

        var created = await merchant.CreatePaymentAsync(reference: "order-42");
        (await merchant.PostAsync($"{Payments}/{created.Id}/capture", null, CancellationToken)).EnsureSuccessStatusCode();

        created.Reference.ShouldBe("order-42");
        (await merchant.GetPaymentAsync(created.Id)).Reference.ShouldBe("order-42");
        // The events endpoint and the webhooks send the same payload (D-030).
        var events = await (await merchant.GetAsync($"{Payments}/{created.Id}/events", CancellationToken))
            .ReadAsync<List<PaymentEventPayload>>();
        events.Select(paymentEvent => paymentEvent.Type).ShouldBe(["payment.authorized", "payment.captured"]);
        events.ShouldAllBe(paymentEvent => paymentEvent.Data.Reference == "order-42");
    }

    [Fact]
    public async Task A_payment_without_a_reference_has_none()
    {
        var merchant = await api.MerchantClientAsync();

        var created = await merchant.CreatePaymentAsync();

        created.Reference.ShouldBeNull();
        var events = await (await merchant.GetAsync($"{Payments}/{created.Id}/events", CancellationToken))
            .ReadAsync<List<PaymentEventPayload>>();
        events.ShouldHaveSingleItem().Data.Reference.ShouldBeNull();
    }

    [Fact]
    public async Task The_list_finds_the_payments_of_a_reference_exactly()
    {
        var merchant = await api.MerchantClientAsync();
        var other = await api.MerchantClientAsync();
        // An order paid again after a decline: two payments with its reference.
        var declined = await merchant.CreatePaymentAsync(SimulatedProcessor.DeclinedInsufficientFunds, reference: "order-1");
        var approved = await merchant.CreatePaymentAsync(reference: "order-1");
        await merchant.CreatePaymentAsync(reference: "order-10");
        await merchant.CreatePaymentAsync();
        await other.CreatePaymentAsync(reference: "order-1");

        var found = await ListAsync(merchant, "?reference=order-1");

        found.Items.Select(item => item.Id).ShouldBe([approved.Id, declined.Id]);
        found.Items.ShouldAllBe(item => item.Reference == "order-1");
        (await ListAsync(merchant, "?reference=ORDER-1")).Items.ShouldBeEmpty();
        (await ListAsync(merchant, "?reference=order")).Items.ShouldBeEmpty();
        (await ListAsync(merchant, "?reference=order-1&status=Declined")).Items.ShouldHaveSingleItem().Id.ShouldBe(declined.Id);
        (await ListAsync(merchant, string.Empty)).Items.Count(item => item.Reference is null).ShouldBe(1);
    }

    [Fact]
    public async Task An_idempotency_key_reused_with_another_reference_is_refused()
    {
        var merchant = await api.MerchantClientAsync();
        var key = Guid.NewGuid().ToString();

        var first = await CreateAsync(merchant, key, "order-7");
        var retry = await CreateAsync(merchant, key, "order-7");
        var other = await CreateAsync(merchant, key, "order-8");
        var withoutReference = await CreateAsync(merchant, key, null);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.GetValues(PaymentsController.IdempotentReplayedHeader).ShouldBe(["true"]);
        (await retry.ReadAsync<PaymentResponse>()).Id.ShouldBe((await first.ReadAsync<PaymentResponse>()).Id);
        other.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        withoutReference.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Theory]
    [InlineData("order 42")]
    [InlineData("")]
    [InlineData("pedido-ñ")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public async Task A_reference_with_spaces_other_characters_or_over_64_is_a_validation_problem(string reference)
    {
        var merchant = await api.MerchantClientAsync();

        var response = await CreateAsync(merchant, Guid.NewGuid().ToString(), reference);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("visible ASCII characters");
    }

    [Fact]
    public async Task A_reference_to_look_up_has_at_most_64_characters()
    {
        var merchant = await api.MerchantClientAsync();

        var response = await merchant.GetAsync($"{Payments}?reference={new string('x', Payment.MaxReferenceLength + 1)}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private static async Task<HttpResponseMessage> CreateAsync(HttpClient merchant, string key, string? reference)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Payments)
        {
            Content = JsonContent.Create(
                new CreatePaymentRequest(1050, Currency.USD, "tok_approved", reference), options: PaymentApi.Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, key);
        return await merchant.SendAsync(request, CancellationToken);
    }

    private static async Task<PaymentPage> ListAsync(HttpClient merchant, string query) =>
        await (await merchant.GetAsync(Payments + query, CancellationToken)).ReadAsync<PaymentPage>();
}
