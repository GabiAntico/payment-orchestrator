using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using PaymentOrchestrator.Api.Middleware;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The proxy chain diagnostic of D-044: what it logs, and that it never logs an address.
public class ProxyChainLoggingTests(ApiFactory factory)
{
    private const string Chain = "203.0.113.99, 203.0.113.10, 198.51.100.1";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_logs_the_whole_chain_before_the_proxies_are_applied_as_tags_never_addresses()
    {
        var logs = new CapturedLogs();
        await using var api = Api(logs, logChain: true);

        await SendThroughProxiesAsync(api);

        var line = logs.Messages.Where(message => message.StartsWith("Proxy chain:", StringComparison.Ordinal)).ShouldHaveSingleItem();
        var tags = string.Join(", ", Chain.Split(", ").Select(ProxyChainLoggingMiddleware.Tag));
        line.ShouldContain($"X-Forwarded-For 3 entries [{tags}]");
        line.ShouldContain("CF-Connecting-IP -");
        line.ShouldNotContain("203.0.113");
        line.ShouldNotContain("198.51.100");
    }

    [Fact]
    public async Task It_is_off_unless_asked_for()
    {
        var logs = new CapturedLogs();
        await using var api = Api(logs, logChain: false);

        await SendThroughProxiesAsync(api);

        logs.Messages.ShouldNotContain(message => message.StartsWith("Proxy chain:", StringComparison.Ordinal));
    }

    [Fact]
    public void A_tag_is_short_the_same_for_the_same_address_and_reveals_nothing()
    {
        var tag = ProxyChainLoggingMiddleware.Tag("203.0.113.10");

        tag.Length.ShouldBe(8);
        ProxyChainLoggingMiddleware.Tag(" 203.0.113.10 ").ShouldBe(tag);
        ProxyChainLoggingMiddleware.Tag("203.0.113.11").ShouldNotBe(tag);
        tag.ShouldNotContain("203");
        ProxyChainLoggingMiddleware.Tag(null).ShouldBe("-");
        ProxyChainLoggingMiddleware.Tag("").ShouldBe("-");
    }

    private WebApplicationFactory<Program> Api(CapturedLogs logs, bool logChain) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting("FORWARDEDHEADERS_ENABLED", "true")
            .UseSetting(Program.ProxyHopsKey, "2")
            .UseSetting(Program.LogProxyChainKey, logChain ? "true" : "false")
            .ConfigureLogging(logging => logging.AddProvider(logs)));

    private static async Task SendThroughProxiesAsync(WebApplicationFactory<Program> api)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Forwarded-For", Chain);
        (await api.CreateClient().SendAsync(request, CancellationToken)).EnsureSuccessStatusCode();
    }

    // Every message logged by the host, formatted.
    private sealed class CapturedLogs : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> messages = new();

        public IReadOnlyCollection<string> Messages => messages;

        public ILogger CreateLogger(string categoryName) => new Logger(messages);

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                messages.Enqueue(formatter(state, exception));
        }
    }
}
