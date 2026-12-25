using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Infrastructure.Processors.MercadoPago;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Infrastructure.MercadoPago;

// What the adapter sends and how it reads each answer (D-058), against answers written here from the documentation.
public sealed class MercadoPagoProcessorTests : IDisposable
{
    private const string OrderId = "ORD-TEST-1";
    private const string PaymentId = "PAY-TEST-1";
    private const string AccessToken = "test-access-token";

    private static readonly string CardToken = new('a', 32);
    private static readonly Guid Attempt = Guid.CreateVersion7();
    private static readonly DateTimeOffset RequestedAt = new(2031, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly Server server = new();
    private readonly Logger logger = new();
    private readonly MercadoPagoOrders orders;
    private readonly MercadoPagoProcessor processor;

    public MercadoPagoProcessorTests()
    {
        orders = new MercadoPagoOrders(AccessToken, server);
        processor = new MercadoPagoProcessor(orders, logger);
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public void Dispose() => orders.Dispose();

    [Fact]
    public void It_takes_only_its_own_tokens_in_pesos_and_holds_the_funds_5_days()
    {
        processor.Profile.TokenPrefix.ShouldBe("mp");
        processor.Profile.Currencies.ShouldBe([Currency.ARS]);
        processor.Profile.IsFeeKnown.ShouldBeFalse();
        processor.Profile.AuthorizationLifetime.ShouldBe(TimeSpan.FromDays(5));
        processor.Profile.PublishesSettlementFiles.ShouldBeFalse();
    }

    [Fact]
    public async Task An_authorization_reserves_the_amount_in_an_order_named_by_the_attempt()
    {
        server.Answers(HttpStatusCode.Created, OrderJson("action_required", "waiting_capture"));

        var result = await AuthorizeAsync();

        result.ShouldBe(new AuthorizationResult(AuthorizationOutcome.Approved, ProcessorPaymentId: OrderId));
        var request = server.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Address.ShouldBe("https://api.mercadopago.com/v1/orders");
        request.Authorization.ShouldBe($"Bearer {AccessToken}");
        request.IdempotencyKey.ShouldBe(Attempt.ToString());
        Same(request.Body, $$"""
            {
              "type": "online",
              "processing_mode": "automatic",
              "capture_mode": "manual",
              "external_reference": "{{Attempt}}",
              "total_amount": "1050.05",
              "transactions": {
                "payments": [
                  {
                    "amount": "1050.05",
                    "payment_method": { "id": "visa", "type": "credit_card", "token": "{{CardToken}}", "installments": 1 }
                  }
                ]
              }
            }
            """);
    }

    [Theory]
    [InlineData("action_required", "waiting_capture", AuthorizationOutcome.Approved, null)]
    [InlineData("processed", "accredited", AuthorizationOutcome.Approved, null)]
    [InlineData("failed", "rejected_by_issuer", AuthorizationOutcome.Declined, "rejected_by_issuer")]
    [InlineData("failed", "insufficient_amount", AuthorizationOutcome.Declined, "insufficient_funds")]
    [InlineData("failed", "card_insufficient_amount", AuthorizationOutcome.Declined, "insufficient_funds")]
    [InlineData("failed", "card_disabled", AuthorizationOutcome.Declined, "card_blocked")]
    [InlineData("canceled", "canceled", AuthorizationOutcome.Declined, "canceled")]
    [InlineData("processing", "in_review", AuthorizationOutcome.Timeout, null)]
    [InlineData("action_required", "pending_challenge", AuthorizationOutcome.Timeout, null)]
    [InlineData("something_new", "something_new", AuthorizationOutcome.Timeout, null)]
    public async Task The_orders_state_is_the_answer(string status, string detail, AuthorizationOutcome outcome, string? reason)
    {
        server.Answers(HttpStatusCode.Created, OrderJson(status, detail));

        (await AuthorizeAsync()).ShouldBe(new AuthorizationResult(outcome, reason, OrderId));
    }

    [Fact]
    public async Task A_failed_order_inside_an_error_is_a_decline()
    {
        server.Answers(
            HttpStatusCode.PaymentRequired,
            $$"""{"errors":[{"code":"failed","message":"","details":[""]}],"data":{{OrderJson("failed", "rejected_by_issuer")}} }""");

        (await AuthorizeAsync()).ShouldBe(new AuthorizationResult(AuthorizationOutcome.Declined, "rejected_by_issuer", OrderId));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, AuthorizationOutcome.Unavailable)]
    [InlineData(HttpStatusCode.Unauthorized, AuthorizationOutcome.Unavailable)]
    [InlineData(HttpStatusCode.TooManyRequests, AuthorizationOutcome.Unavailable)]
    [InlineData(HttpStatusCode.Gone, AuthorizationOutcome.Declined)]
    [InlineData(HttpStatusCode.PaymentRequired, AuthorizationOutcome.Timeout)]
    [InlineData(HttpStatusCode.Conflict, AuthorizationOutcome.Timeout)]
    [InlineData(HttpStatusCode.Locked, AuthorizationOutcome.Timeout)]
    [InlineData(HttpStatusCode.InternalServerError, AuthorizationOutcome.Timeout)]
    [InlineData(HttpStatusCode.BadGateway, AuthorizationOutcome.Timeout)]
    public async Task An_error_without_an_order_is_unavailable_only_when_nothing_can_have_been_reserved(
        HttpStatusCode status, AuthorizationOutcome outcome)
    {
        server.Answers(status, """{"errors":[{"code":"some_code","message":"some message"}]}""");

        (await AuthorizeAsync()).Outcome.ShouldBe(outcome);
    }

    [Theory]
    [InlineData("<html>An error page</html>")]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task An_answer_that_cannot_be_read_has_no_known_outcome(string body)
    {
        server.Answers(HttpStatusCode.Created, body);

        (await AuthorizeAsync()).ShouldBe(new AuthorizationResult(AuthorizationOutcome.Timeout));
    }

    [Theory]
    [InlineData("mp:visa:short")]
    [InlineData("mp:visa")]
    [InlineData("mp::aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("mp:VISA:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task A_token_its_form_cannot_have_made_is_declined_without_asking(string token)
    {
        var result = await processor.AuthorizeAsync(new(Attempt, Ars(1000), token), CancellationToken);

        result.ShouldBe(new AuthorizationResult(AuthorizationOutcome.Declined, "invalid_card_token"));
        server.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task It_is_unavailable_only_when_the_request_never_left()
    {
        server.Fails(new HttpRequestException(HttpRequestError.ConnectionError));
        (await AuthorizeAsync()).ShouldBe(new AuthorizationResult(AuthorizationOutcome.Unavailable));

        // The connection was cut after sending: the order may exist.
        server.Fails(new HttpRequestException(HttpRequestError.ResponseEnded));
        await Should.ThrowAsync<HttpRequestException>(AuthorizeAsync);
    }

    [Theory]
    [InlineData("action_required", "waiting_capture", AuthorizationStatus.Approved, null)]
    [InlineData("processed", "accredited", AuthorizationStatus.Approved, null)]
    [InlineData("failed", "card_disabled", AuthorizationStatus.Declined, "card_blocked")]
    [InlineData("canceled", "canceled", AuthorizationStatus.Declined, "canceled")]
    [InlineData("processing", "in_process", AuthorizationStatus.Pending, null)]
    [InlineData("refunded", "refunded", AuthorizationStatus.Pending, null)]
    public async Task A_status_query_reads_the_order_when_its_id_is_known(
        string status, string detail, AuthorizationStatus expected, string? reason)
    {
        server.Answers(HttpStatusCode.OK, OrderJson(status, detail));

        var result = await processor.GetAuthorizationAsync(new(Attempt, OrderId, RequestedAt), CancellationToken);

        result.ShouldBe(new AuthorizationStatusResult(expected, reason, OrderId));
        server.Requests.ShouldHaveSingleItem().Address.ShouldBe($"https://api.mercadopago.com/v1/orders/{OrderId}");
    }

    [Fact]
    public async Task A_status_query_searches_the_order_by_the_attempt_when_its_answer_was_lost()
    {
        server.Answers(HttpStatusCode.OK, $$"""{"data":[{{OrderJson("action_required", "waiting_capture")}}],"paging":{"total":1} }""");

        var result = await processor.GetAuthorizationAsync(new(Attempt, null, RequestedAt), CancellationToken);

        result.ShouldBe(new AuthorizationStatusResult(AuthorizationStatus.Approved, ProcessorPaymentId: OrderId));
        Uri.UnescapeDataString(server.Requests.ShouldHaveSingleItem().Address).ShouldBe(
            $"https://api.mercadopago.com/v1/orders?external_reference={Attempt}"
            + "&begin_date=2031-03-10T11:00:00.000Z&end_date=2031-03-11T12:00:00.000Z");
    }

    [Fact]
    public async Task An_order_that_is_not_there_was_not_found_but_an_unclear_search_is_asked_again()
    {
        var order = OrderJson("action_required", "waiting_capture");
        (HttpStatusCode Status, string Body, AuthorizationStatus Expected)[] cases =
        [
            (HttpStatusCode.OK, """{"data":[]}""", AuthorizationStatus.NotFound),
            (HttpStatusCode.OK, $$"""{"data":[{{order.Replace(Attempt.ToString(), "another", StringComparison.Ordinal)}}]}""", AuthorizationStatus.NotFound),
            (HttpStatusCode.OK, $$"""{"data":[{{order}},{{order}}]}""", AuthorizationStatus.Pending),
            (HttpStatusCode.OK, "{}", AuthorizationStatus.Pending),
            (HttpStatusCode.TooManyRequests, """{"errors":[]}""", AuthorizationStatus.Pending),
        ];

        foreach (var (status, body, expected) in cases)
        {
            server.Answers(status, body);
            (await processor.GetAuthorizationAsync(new(Attempt, null, RequestedAt), CancellationToken)).Status.ShouldBe(expected, body);
        }
    }

    [Theory]
    [InlineData("capture", "processed", "accredited")]
    [InlineData("cancel", "canceled", "canceled_transaction")]
    public async Task A_capture_and_a_void_are_confirmed_by_the_orders_new_state(string operation, string status, string detail)
    {
        server.Answers(HttpStatusCode.OK, OrderJson(status, detail));

        (await ChangeAsync(operation)).ShouldBeTrue();

        var request = server.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Address.ShouldBe($"https://api.mercadopago.com/v1/orders/{OrderId}/{operation}");
        request.Body.ShouldBeNull();
        request.IdempotencyKey.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("capture", "processed", "accredited", true)] // Done by a call whose answer was lost.
    [InlineData("capture", "action_required", "waiting_capture", false)]
    [InlineData("capture", "canceled", "canceled", false)]
    [InlineData("cancel", "canceled", "canceled", true)]
    [InlineData("cancel", "processed", "accredited", false)] // Collected first: it cannot be released.
    public async Task When_the_change_is_refused_the_order_says_whether_it_was_already_done(
        string operation, string status, string detail, bool done)
    {
        server.Answers(HttpStatusCode.Conflict, """{"errors":[{"code":"cannot_capture_order"}]}""");
        server.Answers(HttpStatusCode.OK, OrderJson(status, detail));

        (await ChangeAsync(operation)).ShouldBe(done);

        server.Requests.Select(request => request.Method).ShouldBe([HttpMethod.Post, HttpMethod.Get]);
    }

    [Fact]
    public async Task Each_try_to_capture_has_a_key_of_its_own()
    {
        for (var i = 0; i < 2; i++)
        {
            server.Answers(HttpStatusCode.InternalServerError, "{}");
            server.Answers(HttpStatusCode.OK, OrderJson("action_required", "waiting_capture"));
            (await ChangeAsync("capture")).ShouldBeFalse();
        }

        server.Requests.Where(request => request.Method == HttpMethod.Post)
            .Select(request => request.IdempotencyKey).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task Nothing_is_sent_for_a_payment_without_an_order()
    {
        (await processor.CaptureAsync(new(Attempt, Ars(1000)), CancellationToken)).ShouldBeFalse();
        (await processor.VoidAsync(new(Attempt, Ars(1000)), CancellationToken)).ShouldBeFalse();
        (await processor.RefundAsync(new(Attempt, "key", Ars(1000), Ars(1000)), CancellationToken)).ShouldBeFalse();

        server.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refund_of_everything_has_no_body()
    {
        server.Answers(HttpStatusCode.OK, OrderJson("processed", "accredited"));
        server.Answers(HttpStatusCode.Created, OrderJson("refunded", "refunded"));

        (await RefundAsync(105_005, inTotal: 105_005)).ShouldBeTrue();

        var refund = server.Requests[^1];
        refund.Method.ShouldBe(HttpMethod.Post);
        refund.Address.ShouldBe($"https://api.mercadopago.com/v1/orders/{OrderId}/refund");
        refund.Body.ShouldBeNull();
    }

    [Theory]
    [InlineData(30_000, 30_000, "300.00")]
    [InlineData(75_005, 105_005, "750.05")] // The rest, after another refund.
    public async Task A_partial_refund_names_the_payment_and_the_amount(long amount, long inTotal, string sent)
    {
        var refunded = inTotal == amount ? "" : Refund("300.00", "processed");
        server.Answers(HttpStatusCode.OK, OrderJson("processed", "partially_refunded", refunded));
        server.Answers(HttpStatusCode.Created, OrderJson("processed", "partially_refunded", Refund(sent, "processing")));

        (await RefundAsync(amount, inTotal)).ShouldBeTrue();

        Same(server.Requests[^1].Body, $$"""{"transactions":[{"id":"{{PaymentId}}","amount":"{{sent}}"}]}""");
    }

    [Theory]
    [InlineData("processed", "300.00")]
    [InlineData("refunded", null)]
    public async Task A_refund_whose_answer_was_lost_is_not_done_again(string status, string? refunded)
    {
        server.Answers(HttpStatusCode.OK, OrderJson(status, status, refunded is null ? "" : Refund(refunded, "processed")));

        (await RefundAsync(30_000, inTotal: 30_000)).ShouldBeTrue();

        server.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Get);
    }

    [Theory]
    [InlineData("300.00", "processed", true)]
    [InlineData("300.00", "failed", false)]
    [InlineData("100.00", "processed", false)]
    public async Task When_a_refund_is_refused_the_order_says_whether_it_was_already_done(string amount, string status, bool done)
    {
        server.Answers(HttpStatusCode.OK, OrderJson("processed", "accredited"));
        server.Answers(HttpStatusCode.Conflict, """{"errors":[{"code":"idempotency_key_already_used"}]}""");
        server.Answers(HttpStatusCode.OK, OrderJson("processed", "partially_refunded", Refund(amount, status)));

        (await RefundAsync(30_000, inTotal: 30_000)).ShouldBe(done);
    }

    [Fact]
    public async Task A_refund_that_failed_is_not_confirmed()
    {
        server.Answers(HttpStatusCode.OK, OrderJson("processed", "accredited"));
        server.Answers(HttpStatusCode.Created, OrderJson("processed", "accredited", Refund("300.00", "failed")));

        (await RefundAsync(30_000, inTotal: 30_000)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_refunds_key_is_the_same_for_a_retry_and_different_for_another_payment()
    {
        var longKey = new string('k', 255);
        var keys = new List<string?>();
        foreach (var attempt in new[] { Attempt, Attempt, Guid.CreateVersion7() })
        {
            server.Answers(HttpStatusCode.OK, OrderJson("processed", "accredited"));
            server.Answers(HttpStatusCode.Created, OrderJson("refunded", "refunded"));
            await processor.RefundAsync(new(attempt, longKey, Ars(1000), Ars(1000), OrderId), CancellationToken);
            keys.Add(server.Requests[^1].IdempotencyKey);
        }

        keys[1].ShouldBe(keys[0]);
        keys[2].ShouldNotBe(keys[0]);
        keys[0]!.Length.ShouldBeLessThanOrEqualTo(128);
    }

    [Fact]
    public async Task The_log_has_neither_the_card_token_nor_the_access_token()
    {
        server.Answers(HttpStatusCode.BadRequest, $$"""{"errors":[{"code":"property_value","message":"{{CardToken}}"}]}""");

        await AuthorizeAsync();

        logger.Lines.ShouldHaveSingleItem().ShouldContain("property_value");
        logger.Lines.ShouldAllBe(line => !line.Contains(CardToken) && !line.Contains(AccessToken));
    }

    private Task<AuthorizationResult> AuthorizeAsync() =>
        processor.AuthorizeAsync(new(Attempt, Ars(105_005), $"mp:visa:{CardToken}"), CancellationToken);

    private Task<bool> ChangeAsync(string operation)
    {
        var request = new PaymentOperationRequest(Attempt, Ars(105_005), OrderId);
        return operation == "capture"
            ? processor.CaptureAsync(request, CancellationToken)
            : processor.VoidAsync(request, CancellationToken);
    }

    private Task<bool> RefundAsync(long amount, long inTotal) =>
        processor.RefundAsync(new(Attempt, "refund-1", Ars(amount), Ars(inTotal), OrderId), CancellationToken);

    private static Money Ars(long amount) => new(amount, Currency.ARS);

    private static string OrderJson(string status, string detail, string refunds = "") =>
        $$"""
        {
          "id": "{{OrderId}}", "type": "online", "external_reference": "{{Attempt}}", "total_amount": "1050.05",
          "status": "{{status}}", "status_detail": "{{detail}}",
          "transactions": {
            "payments": [{ "id": "{{PaymentId}}", "amount": "1050.05", "status": "{{status}}", "status_detail": "{{detail}}" }],
            "refunds": [{{refunds}}]
          }
        }
        """;

    private static string Refund(string amount, string status) =>
        $$"""{ "id": "REF-TEST-1", "transaction_id": "{{PaymentId}}", "amount": "{{amount}}", "status": "{{status}}" }""";

    private static void Same(string? json, string expected) =>
        JsonElement.DeepEquals(JsonElement.Parse(json.ShouldNotBeNull()), JsonElement.Parse(expected)).ShouldBeTrue(json);

    private sealed record Sent(HttpMethod Method, string Address, string? Authorization, string? IdempotencyKey, string? Body);

    // Gives the answers in order, and keeps the requests.
    private sealed class Server : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> answers = new();

        public List<Sent> Requests { get; } = [];

        public void Answers(HttpStatusCode status, string body) =>
            answers.Enqueue(() => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

        public void Fails(Exception exception) => answers.Enqueue(() => throw exception);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new(
                request.Method,
                request.RequestUri!.AbsoluteUri,
                request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("X-Idempotency-Key", out var keys) ? keys.Single() : null,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return answers.Dequeue()();
        }
    }

    private sealed class Logger : ILogger<MercadoPagoProcessor>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
