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

    [Fact]
    public async Task Document_shows_the_idempotency_key_header_and_enums_by_name()
    {
        var json = await factory.CreateClient().GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        var document = JsonDocument.Parse(json).RootElement;

        var create = document.GetProperty("paths").GetProperty("/api/v1/payments").GetProperty("post");
        create.GetProperty("parameters").EnumerateArray()
            .ShouldContain(parameter => parameter.GetProperty("name").GetString() == "Idempotency-Key"
                && parameter.GetProperty("in").GetString() == "header");

        var currency = document.GetProperty("components").GetProperty("schemas").GetProperty("Currency");
        currency.GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ShouldBe(["ARS", "USD"]);

        // A routing rule's currency is optional: null or a Currency, without making Currency itself nullable.
        var ruleCurrency = document.GetProperty("components").GetProperty("schemas").GetProperty("RoutingRuleDto")
            .GetProperty("properties").GetProperty("currency").GetProperty("oneOf").EnumerateArray()
            .Select(option => option.TryGetProperty("$ref", out var reference) ? reference.GetString() : option.GetProperty("type").GetString());
        ruleCurrency.ShouldBe(["null", "#/components/schemas/Currency"], ignoreOrder: true);
    }
}
