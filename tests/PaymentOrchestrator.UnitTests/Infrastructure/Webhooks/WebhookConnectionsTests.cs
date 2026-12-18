using System.Net;
using PaymentOrchestrator.Infrastructure.Webhooks;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Infrastructure.Webhooks;

public class WebhookConnectionsTests
{
    private static readonly IPAddress Public = IPAddress.Parse("93.184.215.14");
    private static readonly IPAddress Metadata = IPAddress.Parse("169.254.169.254");
    private static readonly IPAddress Loopback = IPAddress.Parse("::1");

    [Fact]
    public void Only_public_addresses_are_used()
    {
        WebhookConnections.AllowedAddresses([Metadata, Public, Loopback], allowPrivateNetworks: false).ShouldBe([Public]);
    }

    [Fact]
    public void Local_development_can_use_private_addresses()
    {
        WebhookConnections.AllowedAddresses([Metadata, Public], allowPrivateNetworks: true).ShouldBe([Metadata, Public]);
    }

    [Fact]
    public async Task A_public_name_that_now_resolves_to_a_private_address_is_refused()
    {
        // DNS rebinding: the name was public when the URL was saved; now it points inside the network.
        await Should.ThrowAsync<WebhookAddressRefusedException>(async () =>
            await WebhookConnections.ConnectAsync(
                new DnsEndPoint("hooks.example.com", 443),
                allowPrivateNetworks: false,
                (_, _) => Task.FromResult(new[] { Metadata }),
                TestContext.Current.CancellationToken));
    }
}
