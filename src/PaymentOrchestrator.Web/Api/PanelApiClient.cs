using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace PaymentOrchestrator.Web.Api;

/// <summary>
/// The API calls the panel makes. Requests are never retried: sign-up is not idempotent, and a person can
/// submit again (D-039).
/// </summary>
public sealed class PanelApiClient(HttpClient http, ILogger<PanelApiClient> logger)
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    public Task<ApiResult<SignedUp>> SignUpAsync(SignUpRequest request, CancellationToken cancellationToken) =>
        SendAsync<SignedUp>(() => new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/sign-up") { Content = JsonContent.Create(request) }, cancellationToken);

    public Task<ApiResult<PanelToken>> SignInAsync(TokenRequest request, CancellationToken cancellationToken) =>
        SendAsync<PanelToken>(() => new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/token") { Content = JsonContent.Create(request) }, cancellationToken);

    /// <summary>A page of the signed-in user's merchant's payments, newest first.</summary>
    public Task<ApiResult<PaymentPage>> ListPaymentsAsync(
        string accessToken, PaymentQuery query, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var uri = new StringBuilder("api/v1/payments?limit=").Append(limit.ToString(CultureInfo.InvariantCulture));
        if (query.Status is { } status)
        {
            uri.Append("&status=").Append(Uri.EscapeDataString(status));
        }

        if (query.From is { } from)
        {
            uri.Append("&from=").Append(from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        if (query.To is { } to)
        {
            uri.Append("&to=").Append(to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        if (query.Reference is { } reference)
        {
            uri.Append("&reference=").Append(Uri.EscapeDataString(reference));
        }

        if (query.After is { } after)
        {
            uri.Append("&after=").Append(after.ToString());
        }

        return SendAsync<PaymentPage>(
            () => Authorized(HttpMethod.Get, uri.ToString(), accessToken),
            cancellationToken);
    }

    public Task<ApiResult<PaymentDetail>> GetPaymentAsync(string accessToken, Guid paymentId, CancellationToken cancellationToken) =>
        SendAsync<PaymentDetail>(() => Authorized(HttpMethod.Get, $"api/v1/payments/{paymentId}", accessToken), cancellationToken);

    /// <summary>The payment's status changes, oldest first.</summary>
    public Task<ApiResult<List<PaymentEvent>>> GetEventsAsync(string accessToken, Guid paymentId, CancellationToken cancellationToken) =>
        SendAsync<List<PaymentEvent>>(() => Authorized(HttpMethod.Get, $"api/v1/payments/{paymentId}/events", accessToken), cancellationToken);

    /// <summary>
    /// Refunds part of a captured payment. The same <paramref name="idempotencyKey"/> for the same refund never
    /// refunds twice (D-021): the panel sends the key its form was made with (D-040).
    /// </summary>
    public Task<ApiResult<Refund>> RefundAsync(
        string accessToken, Guid paymentId, RefundRequest request, string idempotencyKey, CancellationToken cancellationToken) =>
        SendAsync<Refund>(
            () =>
            {
                var message = Authorized(HttpMethod.Post, $"api/v1/payments/{paymentId}/refunds", accessToken);
                message.Content = JsonContent.Create(request);
                message.Headers.Add(IdempotencyKeyHeader, idempotencyKey);
                return message;
            },
            cancellationToken);

    /// <summary>The processors payments can be sent to, with their currencies, fees and circuit state.</summary>
    public Task<ApiResult<List<Processor>>> GetProcessorsAsync(string accessToken, CancellationToken cancellationToken) =>
        SendAsync<List<Processor>>(() => Authorized(HttpMethod.Get, "api/v1/processors", accessToken), cancellationToken);

    /// <summary>The merchant's routing rules, in order, with their revision (<see cref="RoutingRules.ETag"/>).</summary>
    public Task<ApiResult<RoutingRules>> GetRoutingRulesAsync(string accessToken, CancellationToken cancellationToken) =>
        SendAsync<RoutingRules>(() => Authorized(HttpMethod.Get, "api/v1/routing-rules", accessToken), cancellationToken, WithETag);

    /// <summary>
    /// Replaces all of the merchant's routing rules, only if they are still at <paramref name="etag"/>: otherwise
    /// nothing changes and the answer is <see cref="ApiError.Stale"/> (D-041).
    /// </summary>
    public Task<ApiResult<RoutingRules>> ReplaceRoutingRulesAsync(
        string accessToken, IReadOnlyList<RoutingRule> rules, string etag, CancellationToken cancellationToken) =>
        SendAsync<RoutingRules>(
            () =>
            {
                var message = Authorized(HttpMethod.Put, "api/v1/routing-rules", accessToken);
                message.Content = JsonContent.Create(new ReplaceRoutingRulesRequest(rules));
                message.Headers.TryAddWithoutValidation("If-Match", etag);
                return message;
            },
            cancellationToken,
            WithETag);

    /// <summary>The processor metrics over these UTC days, both included; the API picks the last 7 days when both are null.</summary>
    public Task<ApiResult<ProcessorMetricsReport>> GetProcessorMetricsAsync(
        string accessToken, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var uri = new StringBuilder("api/v1/processors/metrics");
        var separator = '?';
        foreach (var (name, day) in new[] { ("from", from), ("to", to) })
        {
            if (day is { } value)
            {
                uri.Append(separator).Append(name).Append('=').Append(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                separator = '&';
            }
        }

        return SendAsync<ProcessorMetricsReport>(() => Authorized(HttpMethod.Get, uri.ToString(), accessToken), cancellationToken);
    }

    /// <summary>The merchant's activity over the last 7 days, today included (D-048).</summary>
    public Task<ApiResult<Overview>> GetOverviewAsync(string accessToken, CancellationToken cancellationToken) =>
        SendAsync<Overview>(() => Authorized(HttpMethod.Get, "api/v1/overview", accessToken), cancellationToken);

    /// <summary>A page of what reconciliation found about the merchant's payments, newest settlement day first.</summary>
    public Task<ApiResult<DiscrepancyPage>> ListDiscrepanciesAsync(
        string accessToken, DiscrepancyQuery query, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var uri = new StringBuilder("api/v1/reconciliation/discrepancies?limit=").Append(limit.ToString(CultureInfo.InvariantCulture));
        foreach (var (name, value) in new[]
        {
            ("kind", query.Kind),
            ("processor", query.Processor),
            ("from", query.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("to", query.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("after", query.After?.ToString()),
        })
        {
            if (value is not null)
            {
                uri.Append('&').Append(name).Append('=').Append(Uri.EscapeDataString(value));
            }
        }

        return SendAsync<DiscrepancyPage>(() => Authorized(HttpMethod.Get, uri.ToString(), accessToken), cancellationToken);
    }

    /// <summary>The merchant's webhook endpoint; <see cref="ApiError.NotFound"/> when it has none.</summary>
    public Task<ApiResult<WebhookEndpoint>> GetWebhookEndpointAsync(string accessToken, CancellationToken cancellationToken) =>
        SendAsync<WebhookEndpoint>(() => Authorized(HttpMethod.Get, "api/v1/webhook-endpoint", accessToken), cancellationToken);

    /// <summary>Sets the endpoint's URL. Creating it answers with its secret, the only time it is shown; changing it keeps the secret.</summary>
    public Task<ApiResult<WebhookEndpoint>> SetWebhookEndpointAsync(string accessToken, string url, CancellationToken cancellationToken) =>
        SendAsync<WebhookEndpoint>(
            () =>
            {
                var message = Authorized(HttpMethod.Put, "api/v1/webhook-endpoint", accessToken);
                message.Content = JsonContent.Create(new SetWebhookEndpointRequest(url));
                return message;
            },
            cancellationToken);

    /// <summary>Stops delivering events; <see cref="ApiError.NotFound"/> when there was no endpoint.</summary>
    public Task<ApiResult<Done>> DeleteWebhookEndpointAsync(string accessToken, CancellationToken cancellationToken) =>
        SendAsync<Done>(() => Authorized(HttpMethod.Delete, "api/v1/webhook-endpoint", accessToken), cancellationToken);

    /// <summary>A page of the merchant's webhook deliveries, newest first.</summary>
    public Task<ApiResult<WebhookDeliveryPage>> ListWebhookDeliveriesAsync(
        string accessToken, string? status, Guid? after, int limit, CancellationToken cancellationToken)
    {
        var uri = new StringBuilder("api/v1/webhook-events?limit=").Append(limit.ToString(CultureInfo.InvariantCulture));
        if (status is not null)
        {
            uri.Append("&status=").Append(Uri.EscapeDataString(status));
        }

        if (after is { } cursor)
        {
            uri.Append("&after=").Append(cursor.ToString());
        }

        return SendAsync<WebhookDeliveryPage>(() => Authorized(HttpMethod.Get, uri.ToString(), accessToken), cancellationToken);
    }

    /// <summary>Sends an event again, with a new set of attempts; refused while it is still pending.</summary>
    public Task<ApiResult<WebhookDelivery>> RedeliverAsync(string accessToken, Guid eventId, CancellationToken cancellationToken) =>
        SendAsync<WebhookDelivery>(() => Authorized(HttpMethod.Post, $"api/v1/webhook-events/{eventId}/redeliver", accessToken), cancellationToken);

    private static RoutingRules WithETag(RoutingRules rules, HttpResponseMessage response) => rules with { ETag = response.Headers.ETag?.Tag };

    // read: what the value takes from the answer's headers, such as the ETag.
    private async Task<ApiResult<T>> SendAsync<T>(
        Func<HttpRequestMessage> createRequest, CancellationToken cancellationToken, Func<T, HttpResponseMessage, T>? read = null)
        where T : class
    {
        try
        {
            using var request = createRequest();
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.NoContent && Done.Value is T done)
                {
                    return ApiResult<T>.Success(done);
                }

                var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
                return value is null
                    ? Unavailable<T>(request, "an empty body")
                    : ApiResult<T>.Success(read is null ? value : read(value, response));
            }

            ApiError? error = response.StatusCode switch
            {
                HttpStatusCode.BadRequest => ApiError.Invalid,
                HttpStatusCode.Unauthorized => ApiError.Unauthorized,
                HttpStatusCode.NotFound => ApiError.NotFound,
                HttpStatusCode.Conflict => ApiError.Conflict,
                HttpStatusCode.PreconditionFailed => ApiError.Stale,
                HttpStatusCode.UnprocessableEntity => ApiError.Unprocessable,
                HttpStatusCode.TooManyRequests => ApiError.TooManyRequests,
                HttpStatusCode.ServiceUnavailable => ApiError.Unavailable,
                _ => null,
            };
            return error is { } known
                ? ApiResult<T>.Failure(known, await ProblemCodeAsync(response, cancellationToken))
                : Unavailable<T>(request, $"status {(int)response.StatusCode}");
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "The API could not be reached.");
            return ApiResult<T>.Failure(ApiError.Unavailable);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient's timeout, not the person leaving the page.
            logger.LogWarning(exception, "The API did not answer in time.");
            return ApiResult<T>.Failure(ApiError.Unavailable);
        }
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string uri, string accessToken) =>
        new(method, uri) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", accessToken) } };

    // The problem's stable code (D-020), if the body is a problem that has one.
    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentType?.MediaType is not ("application/problem+json" or "application/json"))
        {
            return null;
        }

        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemCode>(cancellationToken);
            return problem?.Code;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private ApiResult<T> Unavailable<T>(HttpRequestMessage request, string what)
        where T : class
    {
        logger.LogWarning("The API answered {Method} {Path} with {What}.", request.Method, request.RequestUri?.OriginalString, what);
        return ApiResult<T>.Failure(ApiError.Unavailable);
    }
}

internal sealed record ProblemCode(string? Code);
