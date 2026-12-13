using Microsoft.AspNetCore.Mvc.Testing;
using PaymentOrchestrator.Api.Middleware;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class CorrelationIdTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Generates_an_id_when_the_caller_sends_none()
    {
        var response = await SendAsync(correlationId: null);

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single().ShouldMatch("^[0-9a-f]{32}$");
    }

    [Fact]
    public async Task Echoes_a_valid_id_sent_by_the_caller()
    {
        var response = await SendAsync("order-1234_retry.2");

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single().ShouldBe("order-1234_retry.2");
    }

    [Theory]
    [InlineData("has spaces")]
    [InlineData("line\\nbreak")]
    [InlineData("<script>")]
    public async Task Replaces_an_id_with_unsafe_characters(string unsafeId)
    {
        var response = await SendAsync(unsafeId);

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single().ShouldMatch("^[0-9a-f]{32}$");
    }

    [Fact]
    public async Task Replaces_an_id_longer_than_64_characters()
    {
        var response = await SendAsync(new string('a', 65));

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single().ShouldMatch("^[0-9a-f]{32}$");
    }

    private async Task<HttpResponseMessage> SendAsync(string? correlationId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        if (correlationId is not null)
        {
            request.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);
        }

        return await factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
    }
}
