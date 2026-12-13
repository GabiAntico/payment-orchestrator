using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class ApiDocumentationTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar")]
    public async Task Documentation_is_served(string path)
    {
        var response = await factory.CreateClient().GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
