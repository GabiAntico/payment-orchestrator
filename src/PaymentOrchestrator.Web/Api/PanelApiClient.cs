using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;

namespace PaymentOrchestrator.Web.Api;

/// <summary>
/// The API calls the panel makes. Requests are never retried: sign-up is not idempotent, and a person can
/// submit again (D-039).
/// </summary>
public sealed class PanelApiClient(HttpClient http, ILogger<PanelApiClient> logger)
{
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

        if (query.After is { } after)
        {
            uri.Append("&after=").Append(after.ToString());
        }

        return SendAsync<PaymentPage>(
            () => new HttpRequestMessage(HttpMethod.Get, uri.ToString())
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", accessToken) },
            },
            cancellationToken);
    }

    private async Task<ApiResult<T>> SendAsync<T>(Func<HttpRequestMessage> createRequest, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var request = createRequest();
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
                return value is null ? Unavailable<T>(request, "an empty body") : ApiResult<T>.Success(value);
            }

            return response.StatusCode switch
            {
                HttpStatusCode.BadRequest => ApiResult<T>.Failure(ApiError.Invalid),
                HttpStatusCode.Unauthorized => ApiResult<T>.Failure(ApiError.Unauthorized),
                HttpStatusCode.Conflict => ApiResult<T>.Failure(ApiError.EmailTaken),
                HttpStatusCode.TooManyRequests => ApiResult<T>.Failure(ApiError.TooManyRequests),
                _ => Unavailable<T>(request, $"status {(int)response.StatusCode}"),
            };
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

    private ApiResult<T> Unavailable<T>(HttpRequestMessage request, string what)
        where T : class
    {
        logger.LogWarning("The API answered {Method} {Path} with {What}.", request.Method, request.RequestUri?.OriginalString, what);
        return ApiResult<T>.Failure(ApiError.Unavailable);
    }
}
