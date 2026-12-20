namespace PaymentOrchestrator.Api.Middleware;

/// <summary>
/// Gives every request a correlation id: the caller's <c>X-Correlation-Id</c> header when it is
/// valid, or a new one. The id is returned in the response header, added to every log entry
/// written during the request and included in error responses, so a merchant reporting a
/// problem can quote it and we can find the exact request in the logs.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";

    // Callers control this header, and it ends up in logs: limit its size and characters
    // so nobody can inject fake log lines or huge values.
    private const int MaxLength = 64;

    internal static readonly object ItemKey = new();

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = IsValid(context.Request.Headers[HeaderName])
            ? context.Request.Headers[HeaderName].ToString()
            : Guid.NewGuid().ToString("N");

        context.Items[ItemKey] = correlationId;

        // Set when the response starts rather than now: the exception handler clears the
        // headers of a failed response, and the id matters most on exactly those responses.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        // A message template, not a dictionary: the JSON formatter writes CorrelationId as a field,
        // and the simple console formatter prints "CorrelationId:<id>" instead of the dictionary type name.
        using (logger.BeginScope("CorrelationId:{CorrelationId}", correlationId))
        {
            await next(context);
        }
    }

    private static bool IsValid(Microsoft.Extensions.Primitives.StringValues values) =>
        values.Count == 1
        && values[0] is { Length: > 0 and <= MaxLength } value
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}

public static class CorrelationIdHttpContextExtensions
{
    /// <summary>The correlation id of the current request, or null outside <see cref="CorrelationIdMiddleware"/>.</summary>
    public static string? GetCorrelationId(this HttpContext context) =>
        context.Items.TryGetValue(CorrelationIdMiddleware.ItemKey, out var value) ? value as string : null;
}
