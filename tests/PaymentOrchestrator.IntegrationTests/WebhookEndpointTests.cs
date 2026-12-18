using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PaymentOrchestrator.Api.Webhooks;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Webhooks;
using PaymentOrchestrator.Infrastructure.Persistence;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class WebhookEndpointTests(ApiFactory factory)
{
    private const string Path = "/api/v1/webhook-endpoint";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_put_creates_the_endpoint_and_shows_its_secret_once()
    {
        var client = await factory.MerchantClientAsync();
        (await client.GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var created = await PutAsync(client, "https://hooks.example.com/payments");

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var endpoint = await created.ReadAsync<WebhookEndpointResponse>();
        endpoint.Url.ShouldBe("https://hooks.example.com/payments");
        endpoint.Secret.ShouldNotBeNull().ShouldStartWith(WebhookEndpoint.SecretPrefix);

        var read = await (await client.GetAsync(Path, CancellationToken)).ReadAsync<WebhookEndpointResponse>();
        read.ShouldBe(endpoint with { Secret = null });
    }

    [Fact]
    public async Task A_later_put_changes_the_url_and_keeps_the_secret()
    {
        var client = await factory.MerchantClientAsync();
        var created = await (await PutAsync(client, "https://hooks.example.com/payments")).ReadAsync<WebhookEndpointResponse>();

        var changed = await PutAsync(client, "https://other.example.com/hooks");

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var endpoint = await changed.ReadAsync<WebhookEndpointResponse>();
        endpoint.Url.ShouldBe("https://other.example.com/hooks");
        endpoint.Secret.ShouldBeNull();
        endpoint.CreatedAt.ShouldBe(created.CreatedAt);
        (await StoredSecretAsync(endpoint.Url)).ShouldBe(created.Secret);
    }

    [Theory]
    [InlineData("http://hooks.example.com/payments")]
    [InlineData("https://localhost/hooks")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://10.0.0.5/hooks")]
    [InlineData("https://user:password@hooks.example.com/payments")]
    public async Task Urls_that_are_not_https_on_a_public_host_are_refused(string url)
    {
        var client = await factory.MerchantClientAsync();

        await (await PutAsync(client, url)).ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, DomainErrorCodes.InvalidWebhookUrl);

        (await client.GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_empty_url_is_a_bad_request()
    {
        var client = await factory.MerchantClientAsync();

        (await PutAsync(client, "")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deleting_the_endpoint_stops_the_deliveries()
    {
        var client = await factory.MerchantClientAsync();
        await PutAsync(client, "https://hooks.example.com/payments");

        (await client.DeleteAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await client.GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.DeleteAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Each_merchant_sees_only_its_own_endpoint()
    {
        var owner = await factory.MerchantClientAsync();
        await PutAsync(owner, "https://hooks.example.com/payments");
        var other = await factory.MerchantClientAsync();

        (await other.GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.DeleteAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await owner.GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_endpoint_needs_an_api_key()
    {
        using var anonymous = factory.CreateClient();

        (await anonymous.GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string url) =>
        client.PutAsJsonAsync(Path, new SetWebhookEndpointRequest(url), PaymentApi.Json, CancellationToken);

    private async Task<string> StoredSecretAsync(string url)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<WebhookEndpoint>()
            .Where(endpoint => endpoint.Url == url)
            .Select(endpoint => endpoint.Secret)
            .SingleAsync(CancellationToken);
    }
}
