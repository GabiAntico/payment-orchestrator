using System.Net;
using System.Net.Sockets;
using PaymentOrchestrator.Application.Webhooks;

namespace PaymentOrchestrator.Infrastructure.Webhooks;

/// <summary>
/// How deliveries connect (D-030). The URL was checked when it was saved (D-029), but a public name can
/// later resolve to a private address (DNS rebinding): every address is checked again here, right before
/// connecting, and only public ones are used.
/// </summary>
internal static class WebhookConnections
{
    public static SocketsHttpHandler CreateHandler(bool allowPrivateNetworks) => new()
    {
        // A redirect could lead to a private address, or to the same check again: a 3xx is a failed attempt.
        AllowAutoRedirect = false,

        // A proxy would make the connection itself, past the address check.
        UseProxy = false,
        UseCookies = false,

        // Connections are reused for a while, then made again, so a changed DNS answer is checked again.
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = (context, cancellationToken) =>
            ConnectAsync(context.DnsEndPoint, allowPrivateNetworks, Dns.GetHostAddressesAsync, cancellationToken),
    };

    /// <exception cref="WebhookAddressRefusedException">The name resolves to no public address.</exception>
    internal static async ValueTask<Stream> ConnectAsync(
        DnsEndPoint endPoint,
        bool allowPrivateNetworks,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        CancellationToken cancellationToken)
    {
        var addresses = AllowedAddresses(await resolve(endPoint.Host, cancellationToken), allowPrivateNetworks);
        if (addresses.Count == 0)
        {
            throw new WebhookAddressRefusedException();
        }

        SocketException? lastError = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(address, endPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException exception)
            {
                socket.Dispose();
                lastError = exception;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw lastError!;
    }

    /// <summary>The addresses a delivery may connect to: only public ones, unless private networks are allowed.</summary>
    internal static IReadOnlyList<IPAddress> AllowedAddresses(IEnumerable<IPAddress> addresses, bool allowPrivateNetworks) =>
        allowPrivateNetworks ? [.. addresses] : [.. addresses.Where(NetworkAddresses.IsPublic)];
}

internal sealed class WebhookAddressRefusedException()
    : Exception("The endpoint's host resolves to no public address.");
