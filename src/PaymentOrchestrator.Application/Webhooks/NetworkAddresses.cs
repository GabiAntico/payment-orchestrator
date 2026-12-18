using System.Net;

namespace PaymentOrchestrator.Application.Webhooks;

/// <summary>
/// Which addresses are on the public internet. A webhook must never reach this server's own network:
/// a merchant could otherwise make the orchestrator call its internal services or the cloud metadata
/// endpoint (server-side request forgery, D-029).
/// </summary>
public static class NetworkAddresses
{
    private static readonly IPNetwork[] NotPublic =
    [
        // IPv4: "this" network, private, shared (carrier-grade NAT), loopback, link-local (cloud metadata),
        // protocol assignments, documentation, benchmarking, multicast, reserved and broadcast.
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"),
        IPNetwork.Parse("192.0.2.0/24"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("198.18.0.0/15"),
        IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"),
        IPNetwork.Parse("224.0.0.0/4"),
        IPNetwork.Parse("240.0.0.0/4"),

        // IPv6: unspecified, loopback and IPv4-compatible (::a.b.c.d), unique local, link-local, documentation
        // and multicast.
        IPNetwork.Parse("::/96"),
        IPNetwork.Parse("fc00::/7"),
        IPNetwork.Parse("fe80::/10"),
        IPNetwork.Parse("2001:db8::/32"),
        IPNetwork.Parse("ff00::/8"),

        // IPv6 transition mechanisms that carry an IPv4 address inside: NAT64 (well-known and local-use), 6to4
        // and Teredo. Through a gateway they can reach any IPv4 host, private ones included; no legitimate
        // webhook receiver needs them.
        IPNetwork.Parse("64:ff9b::/96"),
        IPNetwork.Parse("64:ff9b:1::/48"),
        IPNetwork.Parse("2002::/16"),
        IPNetwork.Parse("2001::/32"),
    ];

    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        // ::ffff:10.0.0.1 is 10.0.0.1: judged as the IPv4 address it carries.
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return !NotPublic.Any(network => network.Contains(address));
    }
}
