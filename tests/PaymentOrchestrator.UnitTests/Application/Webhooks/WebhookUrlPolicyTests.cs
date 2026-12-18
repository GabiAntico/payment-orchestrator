using Microsoft.Extensions.Options;
using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Domain.Common;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Webhooks;

public class WebhookUrlPolicyTests
{
    [Theory]
    [InlineData("https://hooks.example.com/payments")]
    [InlineData("https://hooks.example.com:8443/payments?merchant=42")]
    [InlineData("https://8.8.8.8/hooks")]
    public void Https_urls_on_public_hosts_are_allowed(string url) =>
        Policy().Check(url).AbsoluteUri.ShouldBe(new Uri(url).AbsoluteUri);

    [Theory]
    [InlineData("https://localhost/hooks")]
    [InlineData("https://api.localhost/hooks")]
    [InlineData("https://127.0.0.1/hooks")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://10.0.0.5/hooks")]
    [InlineData("https://[::1]/hooks")]
    [InlineData("https://[::ffff:192.168.0.1]/hooks")]
    [InlineData("https://intranet/hooks")]
    [InlineData("https://billing.internal/hooks")]
    [InlineData("https://printer.local/hooks")]
    public void Private_hosts_are_refused(string url) => ShouldBeRefused(Policy(), url);

    [Theory]
    [InlineData("http://hooks.example.com/payments")]
    [InlineData("ftp://hooks.example.com/payments")]
    [InlineData("/payments")]
    [InlineData("not a url")]
    public void Only_https_urls_are_allowed(string url) => ShouldBeRefused(Policy(), url);

    [Fact]
    public void Local_development_can_allow_http_and_private_hosts()
    {
        var policy = Policy(new WebhookOptions { AllowHttp = true, AllowPrivateNetworks = true });

        policy.Check("http://localhost:5050/hooks").Host.ShouldBe("localhost");
        policy.Check("http://192.168.1.20/hooks").Scheme.ShouldBe("http");
    }

    [Fact]
    public void Allowing_http_does_not_allow_private_hosts()
    {
        ShouldBeRefused(Policy(new WebhookOptions { AllowHttp = true }), "http://127.0.0.1/hooks");
    }

    private static WebhookUrlPolicy Policy(WebhookOptions? options = null) => new(Options.Create(options ?? new WebhookOptions()));

    private static void ShouldBeRefused(WebhookUrlPolicy policy, string url) =>
        Should.Throw<DomainException>(() => policy.Check(url)).Code.ShouldBe(DomainErrorCodes.InvalidWebhookUrl);
}
