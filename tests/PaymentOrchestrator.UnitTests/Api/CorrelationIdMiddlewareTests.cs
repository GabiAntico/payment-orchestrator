using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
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

    [Fact]
    public async Task Log_scope_carries_the_id_as_a_field_and_as_readable_text()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdMiddleware.HeaderName] = "order-1234";
        var logger = new ScopeRecordingLogger();

        await new CorrelationIdMiddleware(_ => Task.CompletedTask, logger).InvokeAsync(context);

        var scope = logger.Scopes.ShouldHaveSingleItem();
        // What the simple console formatter prints (Development).
        scope.ToString().ShouldBe("CorrelationId:order-1234");
        // What the JSON console formatter writes as a field (other environments).
        scope.ShouldBeAssignableTo<IEnumerable<KeyValuePair<string, object?>>>()!
            .ShouldContain(new KeyValuePair<string, object?>("CorrelationId", "order-1234"));
    }

    private sealed class ScopeRecordingLogger : ILogger<CorrelationIdMiddleware>
    {
        public List<object> Scopes { get; } = [];

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull
        {
            Scopes.Add(state);
            return NullScope.Instance;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
