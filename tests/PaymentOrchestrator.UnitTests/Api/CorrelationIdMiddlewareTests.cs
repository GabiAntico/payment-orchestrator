using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PaymentOrchestrator.Api.Middleware;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Api;

/// <summary>
/// Cases that cannot go through HttpClient (it refuses headers with line breaks), so the
/// middleware is invoked directly. A caller-controlled id with CR/LF could forge log lines.
/// </summary>
public class CorrelationIdMiddlewareTests
{
    [Theory]
    [InlineData("a\r\nb")]
    [InlineData("ok\nfake log line")]
    [InlineData("tab\tseparated")]
    public async Task Replaces_an_id_with_control_characters(string unsafeId)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdMiddleware.HeaderName] = unsafeId;
        string? idSeenByTheRestOfThePipeline = null;

        var middleware = new CorrelationIdMiddleware(
            next: httpContext =>
            {
                idSeenByTheRestOfThePipeline = httpContext.GetCorrelationId();
                return Task.CompletedTask;
            },
            NullLogger<CorrelationIdMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        idSeenByTheRestOfThePipeline.ShouldNotBeNull();
        idSeenByTheRestOfThePipeline.ShouldMatch("^[0-9a-f]{32}$");
    }

    [Fact]
    public async Task Ignores_the_header_when_it_is_sent_more_than_once()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdMiddleware.HeaderName] = new[] { "first", "second" };
        string? idSeenByTheRestOfThePipeline = null;

        var middleware = new CorrelationIdMiddleware(
            next: httpContext =>
            {
                idSeenByTheRestOfThePipeline = httpContext.GetCorrelationId();
                return Task.CompletedTask;
            },
            NullLogger<CorrelationIdMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        idSeenByTheRestOfThePipeline.ShouldNotBeNull();
        idSeenByTheRestOfThePipeline.ShouldMatch("^[0-9a-f]{32}$");
    }
}
