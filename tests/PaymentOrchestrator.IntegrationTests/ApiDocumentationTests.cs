using System.Net;
using System.Text.Json;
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

    [Fact]
    public async Task Document_requires_the_api_key_except_on_anonymous_operations()
    {
        var json = await factory.CreateClient().GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        var document = JsonDocument.Parse(json).RootElement;

        var scheme = document.GetProperty("components").GetProperty("securitySchemes").GetProperty("ApiKey");
        scheme.GetProperty("in").GetString().ShouldBe("header");
        scheme.GetProperty("name").GetString().ShouldBe("X-Api-Key");

        var merchants = document.GetProperty("paths");
        merchants.GetProperty("/api/v1/merchants").GetProperty("post").TryGetProperty("security", out _).ShouldBeFalse();
        merchants.GetProperty("/api/v1/merchants/me").GetProperty("get").GetProperty("security").GetArrayLength().ShouldBe(1);
    }
}
