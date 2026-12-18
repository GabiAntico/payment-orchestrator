using System.Net;
using PaymentOrchestrator.Application.Webhooks;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Application.Webhooks;

public class NetworkAddressesTests
{
    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("172.32.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("2606:4700:4700::1111")]
    public void Addresses_on_the_internet_are_public(string address) =>
        NetworkAddresses.IsPublic(IPAddress.Parse(address)).ShouldBeTrue();

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")] // The cloud metadata endpoint.
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("ff02::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::10.0.0.1")] // IPv4-compatible.
    [InlineData("64:ff9b::a9fe:a9fe")] // 169.254.169.254 through NAT64.
    [InlineData("64:ff9b:1::a00:1")] // Local-use NAT64.
    [InlineData("2002:a00:1::1")] // 6to4 of 10.0.0.1.
    [InlineData("2001:0:4136:e378::1")] // Teredo.
    public void Addresses_on_private_or_special_networks_are_not_public(string address) =>
        NetworkAddresses.IsPublic(IPAddress.Parse(address)).ShouldBeFalse();
}
