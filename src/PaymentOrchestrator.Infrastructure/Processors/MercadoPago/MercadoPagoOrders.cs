using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaymentOrchestrator.Infrastructure.Processors.MercadoPago;

/// <summary>
/// Mercado Pago's Orders API over HTTP (D-058): sends the requests and reads the answers, without deciding what they
/// mean. Nothing here is logged: an answer has details of the payer and the card.
/// </summary>
internal sealed class MercadoPagoOrders : IDisposable
{
    private const string Orders = "v1/orders";

    private static readonly Uri BaseAddress = new("https://api.mercadopago.com/");

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // Amounts are strings such as "24.90".
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly HttpClient client;

    // The access token never follows a redirect to another host, and the pool notices a change of address.
    public MercadoPagoOrders(string accessToken)
        : this(accessToken, new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
    }

    internal MercadoPagoOrders(string accessToken, HttpMessageHandler handler)
    {
        // Whoever calls the processor sets the time limit (PaymentService.ProcessorCallTimeout).
        client = new HttpClient(handler) { BaseAddress = BaseAddress, Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PaymentOrchestrator/1.0");
    }

    public Task<OrderAnswer> CreateAsync(NewOrder order, string idempotencyKey, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, Orders, idempotencyKey, order, cancellationToken);

    public Task<OrderAnswer> GetAsync(string orderId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, PathOf(orderId), null, null, cancellationToken);

    /// <summary>Collects the whole reserved amount.</summary>
    public Task<OrderAnswer> CaptureAsync(string orderId, string idempotencyKey, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"{PathOf(orderId)}/capture", idempotencyKey, null, cancellationToken);

    /// <summary>Releases the reserved amount.</summary>
    public Task<OrderAnswer> CancelAsync(string orderId, string idempotencyKey, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"{PathOf(orderId)}/cancel", idempotencyKey, null, cancellationToken);

    /// <param name="partial">What to return and of which payment; null to return the whole order.</param>
    public Task<OrderAnswer> RefundAsync(string orderId, string idempotencyKey, RefundedPayment? partial, CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Post,
            $"{PathOf(orderId)}/refund",
            idempotencyKey,
            partial is null ? null : new NewRefund([partial]),
            cancellationToken);

    /// <summary>The orders with this reference made between two dates, at most 30 days apart; null when it did not say.</summary>
    public async Task<IReadOnlyList<Order>?> SearchAsync(
        string externalReference, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var query = $"{Orders}?external_reference={Uri.EscapeDataString(externalReference)}&begin_date={Date(from)}&end_date={Date(to)}";
        using var response = await client.GetAsync(new Uri(query, UriKind.Relative), cancellationToken);
        return response.IsSuccessStatusCode ? (await ReadAsync<FoundOrders>(response, cancellationToken))?.Data : null;
    }

    public void Dispose() => client.Dispose();

    private static string PathOf(string orderId) => $"{Orders}/{Uri.EscapeDataString(orderId)}";

    private static string Date(DateTimeOffset date) =>
        Uri.EscapeDataString(date.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));

    private async Task<OrderAnswer> SendAsync(
        HttpMethod method, string path, string? idempotencyKey, object? body, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (idempotencyKey is not null)
        {
            message.Headers.Add("X-Idempotency-Key", idempotencyKey);
        }

        if (body is not null)
        {
            message.Content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), Json), Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(message, cancellationToken);
        var answer = await ReadAsync<AnswerBody>(response, cancellationToken);
        return new(
            response.StatusCode,
            answer?.Order,
            answer?.Errors is { } errors ? [.. errors.Select(error => error.Code).OfType<string>()] : [],
            response.Headers.TryGetValues("x-request-id", out var ids) ? ids.FirstOrDefault() : null);
    }

    // Null when the body is not the JSON expected: a proxy's error page, or an answer cut short.
    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(cancellationToken), Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // An order, or a list of errors, which may come with the order they are about.
    private sealed record AnswerBody(
        string? Id,
        string? ExternalReference,
        string? Status,
        string? StatusDetail,
        decimal? TotalAmount,
        OrderTransactions? Transactions,
        Order? Data,
        IReadOnlyList<AnswerError>? Errors)
    {
        [JsonIgnore]
        public Order? Order =>
            Data is { Id: not null } ? Data
            : Id is null ? null
            : new(Id, ExternalReference, Status, StatusDetail, TotalAmount, Transactions);
    }

    private sealed record AnswerError(string? Code);

    private sealed record FoundOrders(IReadOnlyList<Order>? Data);

    private sealed record NewRefund(IReadOnlyList<RefundedPayment> Transactions);
}

/// <param name="Order">The order the answer is about; null when it has none, as most errors do.</param>
/// <param name="ErrorCodes">Such as <c>cannot_capture_order</c>.</param>
/// <param name="RequestId">What Mercado Pago's support asks for.</param>
internal sealed record OrderAnswer(HttpStatusCode Status, Order? Order, IReadOnlyList<string> ErrorCodes, string? RequestId)
{
    public bool IsSuccess => (int)Status is >= 200 and < 300;
}

/// <summary>An order: one purchase, with one payment here.</summary>
internal sealed record Order(
    string? Id, string? ExternalReference, string? Status, string? StatusDetail, decimal? TotalAmount, OrderTransactions? Transactions);

internal sealed record OrderTransactions(IReadOnlyList<OrderPayment>? Payments, IReadOnlyList<OrderRefund>? Refunds);

internal sealed record OrderPayment(string? Id, string? Status, string? StatusDetail);

internal sealed record OrderRefund(string? Id, decimal? Amount, string? Status);

/// <param name="Id">The payment's id, inside the order.</param>
/// <param name="Amount">Such as <c>24.90</c>.</param>
internal sealed record RefundedPayment(string Id, string Amount);

/// <summary>The body that creates an order: one card payment, only reserved until it is captured.</summary>
internal sealed record NewOrder(string ExternalReference, string TotalAmount, NewOrder.NewTransactions Transactions)
{
    public string Type => "online";

    public string ProcessingMode => "automatic";

    /// <summary>Only reserves the amount: collecting it is another call.</summary>
    public string CaptureMode => "manual";

    /// <param name="paymentMethod">The card's brand as Mercado Pago names it, such as <c>visa</c> or <c>master</c>.</param>
    public static NewOrder ForCard(string reference, string amount, string paymentMethod, string cardToken) =>
        new(reference, amount, new([new(amount, new(paymentMethod, cardToken))]));

    internal sealed record NewTransactions(IReadOnlyList<NewPayment> Payments);

    internal sealed record NewPayment(string Amount, NewPaymentMethod PaymentMethod);

    internal sealed record NewPaymentMethod(string Id, string Token)
    {
        public string Type => "credit_card";

        public int Installments => 1;
    }
}
