using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Webhooks;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Domain.Webhooks;

public class WebhookEndpointTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MerchantId = Guid.CreateVersion7();
    private static readonly Uri Url = new("https://hooks.example.com/payments");

    [Fact]
    public void A_new_endpoint_has_a_random_secret_in_the_standard_webhooks_format()
    {
        var endpoint = WebhookEndpoint.Create(MerchantId, Url, Now);
        var other = WebhookEndpoint.Create(MerchantId, Url, Now);

        endpoint.Secret.ShouldStartWith(WebhookEndpoint.SecretPrefix);
        Convert.FromBase64String(endpoint.Secret[WebhookEndpoint.SecretPrefix.Length..]).Length.ShouldBe(32);
        other.Secret.ShouldNotBe(endpoint.Secret);
        endpoint.Url.ShouldBe(Url.AbsoluteUri);
        endpoint.MerchantId.ShouldBe(MerchantId);
    }

    [Fact]
    public void Changing_the_url_keeps_the_secret()
    {
        var endpoint = WebhookEndpoint.Create(MerchantId, Url, Now);
        var secret = endpoint.Secret;

        endpoint.ChangeUrl(new Uri("https://other.example.com/hooks"), Now.AddDays(1));

        endpoint.Url.ShouldBe("https://other.example.com/hooks");
        endpoint.Secret.ShouldBe(secret);
        endpoint.CreatedAt.ShouldBe(Now);
        endpoint.UpdatedAt.ShouldBe(Now.AddDays(1));
    }

    [Theory]
    [InlineData("ftp://hooks.example.com/payments")]
    [InlineData("https://user:password@hooks.example.com/payments")]
    public void Only_http_urls_without_credentials_are_accepted(string url) =>
        Should.Throw<DomainException>(() => WebhookEndpoint.Create(MerchantId, new Uri(url), Now))
            .Code.ShouldBe(DomainErrorCodes.InvalidWebhookUrl);

    [Fact]
    public void A_url_longer_than_its_column_is_refused() =>
        Should.Throw<DomainException>(() => WebhookEndpoint.Create(
            MerchantId, new Uri("https://hooks.example.com/" + new string('a', WebhookEndpoint.MaxUrlLength)), Now));
}
