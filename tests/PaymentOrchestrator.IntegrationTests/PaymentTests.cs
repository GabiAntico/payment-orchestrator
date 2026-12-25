using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Merchants;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class PaymentTests(ApiFactory factory)
{
    // The API's JSON: enums by name.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly CreatePaymentRequest Approved = new(1050, Currency.USD, "tok_approved");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_approved_payment_is_created_authorized_and_can_be_read_back()
    {
        var client = await MerchantClientAsync();

        var response = await CreateAsync(client, Approved, NewKey());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Contains(PaymentsController.IdempotentReplayedHeader).ShouldBeFalse();
        var payment = await ReadAsync<PaymentResponse>(response);
        payment.Status.ShouldBe(PaymentStatus.Authorized);
        payment.Amount.ShouldBe(1050);
        payment.Currency.ShouldBe(Currency.USD);
        payment.AuthorizationExpiresAt.ShouldBe(payment.AuthorizedAt + Payment.DefaultAuthorizationLifetime);
        response.Headers.Location!.ToString().ShouldEndWith($"/api/v1/payments/{payment.Id}");

        var read = await client.GetAsync(response.Headers.Location, CancellationToken);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadAsync<PaymentResponse>(read)).ShouldBeSamePaymentAs(payment);
    }

    [Fact]
    public async Task Enums_travel_by_name()
    {
        var client = await MerchantClientAsync();

        var body = await (await CreateAsync(client, Approved, NewKey())).Content.ReadAsStringAsync(CancellationToken);

        body.ShouldContain("\"currency\":\"USD\"");
        body.ShouldContain("\"status\":\"Authorized\"");
    }

    [Theory]
    [InlineData("tok_declined_insufficient_funds", PaymentStatus.Declined, "insufficient_funds")]
    [InlineData("tok_declined_card_blocked", PaymentStatus.Declined, "card_blocked")]
    [InlineData("tok_processor_unavailable", PaymentStatus.Failed, "no_processor_available")]
    [InlineData("tok_processor_timeout", PaymentStatus.Unknown, "processor_timeout")]
    public async Task The_processor_outcome_decides_the_status(string token, PaymentStatus status, string reason)
    {
        var client = await MerchantClientAsync();

        var response = await CreateAsync(client, Approved with { PaymentMethodToken = token }, NewKey());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var payment = await ReadAsync<PaymentResponse>(response);
        payment.Status.ShouldBe(status);
        payment.StatusReason.ShouldBe(reason);
        payment.AuthorizedAt.ShouldBeNull();
    }

    [Fact]
    public async Task A_retry_with_the_same_key_returns_the_same_payment()
    {
        var client = await MerchantClientAsync();
        var key = NewKey();
        var first = await ReadAsync<PaymentResponse>(await CreateAsync(client, Approved, key));

        var retry = await CreateAsync(client, Approved, key);

        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.GetValues(PaymentsController.IdempotentReplayedHeader).ShouldBe(["true"]);
        (await ReadAsync<PaymentResponse>(retry)).ShouldBeSamePaymentAs(first);
    }

    [Fact]
    public async Task Reusing_a_key_for_a_different_request_is_rejected()
    {
        var client = await MerchantClientAsync();
        var key = NewKey();
        await CreateAsync(client, Approved, key);

        var response = await CreateAsync(client, Approved with { Amount = 2000 }, key);

        await ShouldBeProblemAsync(response, HttpStatusCode.UnprocessableEntity, PaymentsController.KeyReusedCode);
    }

    [Fact]
    public async Task A_key_whose_request_is_still_running_gets_a_conflict()
    {
        var (client, merchantId) = await MerchantClientWithIdAsync();
        var key = NewKey();
        await StartRequestAsync(merchantId, key, Approved);

        var response = await CreateAsync(client, Approved, key);

        await ShouldBeProblemAsync(response, HttpStatusCode.Conflict, PaymentsController.KeyInUseCode);
        response.Headers.RetryAfter.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_request_that_stopped_before_saving_its_result_is_recovered_as_unknown()
    {
        var (client, merchantId) = await MerchantClientWithIdAsync();
        var key = NewKey();
        await StartRequestAsync(merchantId, key, Approved, DateTimeOffset.UtcNow - IdempotencyRecord.AbandonedAfter - TimeSpan.FromSeconds(1));

        var recovered = await CreateAsync(client, Approved, key);
        var retry = await CreateAsync(client, Approved, key);

        recovered.StatusCode.ShouldBe(HttpStatusCode.Created);
        recovered.Headers.GetValues(PaymentsController.IdempotentReplayedHeader).ShouldBe(["true"]);
        var payment = await ReadAsync<PaymentResponse>(recovered);
        payment.Status.ShouldBe(PaymentStatus.Unknown);
        payment.StatusReason.ShouldBe(PaymentService.ProcessingInterrupted);
        (await ReadAsync<PaymentResponse>(retry)).ShouldBeSamePaymentAs(payment);
    }

    [Fact]
    public async Task Concurrent_requests_with_the_same_key_create_one_payment()
    {
        var client = await MerchantClientAsync();
        var key = NewKey();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CreateAsync(client, Approved, key)));

        // Whatever the timing, every request either gets the one payment or is told to retry.
        responses.ShouldAllBe(response => response.StatusCode == HttpStatusCode.Created || response.StatusCode == HttpStatusCode.Conflict);
        var created = responses.Where(response => response.StatusCode == HttpStatusCode.Created).ToList();
        created.ShouldNotBeEmpty();
        var ids = await Task.WhenAll(created.Select(async response => (await ReadAsync<PaymentResponse>(response)).Id));
        ids.Distinct().Count().ShouldBe(1);
    }

    [Fact]
    public async Task Keys_belong_to_each_merchant()
    {
        var key = NewKey();

        var first = await ReadAsync<PaymentResponse>(await CreateAsync(await MerchantClientAsync(), Approved, key));
        var second = await CreateAsync(await MerchantClientAsync(), Approved, key);

        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.Headers.Contains(PaymentsController.IdempotentReplayedHeader).ShouldBeFalse();
        (await ReadAsync<PaymentResponse>(second)).Id.ShouldNotBe(first.Id);
    }

    [Fact]
    public async Task A_merchant_cannot_read_another_merchants_payment()
    {
        var owner = await MerchantClientAsync();
        var payment = await ReadAsync<PaymentResponse>(await CreateAsync(owner, Approved, NewKey()));

        var response = await (await MerchantClientAsync()).GetAsync($"/api/v1/payments/{payment.Id}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task The_idempotency_key_is_required(string? key)
    {
        var response = await CreateAsync(await MerchantClientAsync(), Approved, key);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync<ValidationProblemDetails>(response)).Errors.ShouldContainKey(PaymentsController.IdempotencyKeyHeader);
    }

    [Theory]
    [InlineData("order 1001")]
    [InlineData("pedido-\u00e9")]
    public async Task The_idempotency_key_is_visible_ascii(string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments") { Content = JsonContent.Create(Approved, options: Json) };
        request.Headers.TryAddWithoutValidation(PaymentsController.IdempotencyKeyHeader, key);

        var response = await (await MerchantClientAsync()).SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync<ValidationProblemDetails>(response)).Errors.ShouldContainKey(PaymentsController.IdempotencyKeyHeader);
    }

    [Fact]
    public async Task The_idempotency_key_has_at_most_255_characters()
    {
        var client = await MerchantClientAsync();

        (await CreateAsync(client, Approved, new string('k', 255))).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await CreateAsync(client, Approved, new string('k', 256))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("""{ "amount": 0, "currency": "USD", "paymentMethodToken": "tok_approved" }""")]
    [InlineData("""{ "amount": -100, "currency": "USD", "paymentMethodToken": "tok_approved" }""")]
    [InlineData("""{ "amount": 1050, "currency": "EUR", "paymentMethodToken": "tok_approved" }""")]
    [InlineData("""{ "amount": 1050, "currency": 840, "paymentMethodToken": "tok_approved" }""")]
    [InlineData("""{ "amount": 1050, "paymentMethodToken": "tok_approved" }""")]
    [InlineData("""{ "amount": 1050, "currency": "USD" }""")]
    public async Task Invalid_payments_are_rejected_before_anything_is_charged(string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, NewKey());

        var response = await (await MerchantClientAsync()).SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Payments_need_an_api_key()
    {
        var response = await CreateAsync(factory.CreateClient(), Approved, NewKey());

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static string NewKey() => Guid.NewGuid().ToString();

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json, CancellationToken))!;

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await ReadAsync<ProblemDetails>(response);
        problem.Extensions["code"]?.ToString().ShouldBe(code);
        problem.Extensions.ShouldContainKey("correlationId");
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, CreatePaymentRequest payment, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments") { Content = JsonContent.Create(payment, options: Json) };
        if (key is not null)
        {
            request.Headers.Add(PaymentsController.IdempotencyKeyHeader, key);
        }

        return client.SendAsync(request, CancellationToken);
    }

    private async Task<HttpClient> MerchantClientAsync() => (await MerchantClientWithIdAsync()).Client;

    private async Task<(HttpClient Client, Guid MerchantId)> MerchantClientWithIdAsync()
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/merchants", new RegisterMerchantRequest("Payments Store"), CancellationToken);
        var merchant = (await response.Content.ReadFromJsonAsync<RegisteredMerchantResponse>(CancellationToken))!;
        client.DefaultRequestHeaders.Add(ApiKeyAuthentication.HeaderName, merchant.ApiKey);

        return (client, merchant.Id);
    }

    // Leaves a key as a request that is still running, or that stopped, would: saved, but not completed.
    private async Task StartRequestAsync(Guid merchantId, string key, CreatePaymentRequest request, DateTimeOffset? startedAt = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var command = new CreatePaymentCommand(new Money(request.Amount, request.Currency), request.PaymentMethodToken);
        var payment = Payment.Create(merchantId, command.Amount, command.PaymentMethodToken, startedAt ?? DateTimeOffset.UtcNow);
        scope.ServiceProvider.GetRequiredService<IPaymentRepository>().Add(payment);
        scope.ServiceProvider.GetRequiredService<IIdempotencyRecordRepository>()
            .Add(IdempotencyRecord.Start(merchantId, key, command.Fingerprint(), payment.Id, payment.CreatedAt));
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken);
    }
}
