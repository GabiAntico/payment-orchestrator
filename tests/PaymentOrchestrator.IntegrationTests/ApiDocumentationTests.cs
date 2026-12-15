using System.Net;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class ApiDocumentationTests(ApiFactory factory)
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
