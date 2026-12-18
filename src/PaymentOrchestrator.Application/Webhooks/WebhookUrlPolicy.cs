using System.Net;
using Microsoft.Extensions.Options;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Application.Webhooks;

/// <summary>
/// Which URLs a merchant may receive webhooks at (D-029): https, on a public host. Checked when the URL is
/// saved, so a mistake is answered at once. A name can still resolve to a private address later (DNS
/// rebinding), so the delivery checks every address again when it connects (plan PR 11c).
/// </summary>
public sealed class WebhookUrlPolicy(IOptions<WebhookOptions> options)
{
    // Names that never leave the machine or the local network.
    private static readonly string[] LocalNameSuffixes = [".localhost", ".local", ".internal"];

    /// <exception cref="DomainException">The URL is not allowed.</exception>
    public Uri Check(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw Invalid("The URL must be an absolute http or https URL.");
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !options.Value.AllowHttp)
        {
            throw Invalid("The URL must use https: deliveries carry payment data.");
        }

        if (!options.Value.AllowPrivateNetworks && IsPrivateHost(uri))
        {
            throw Invalid("The URL must point to a public host, not to a private network.");
        }

        return uri;
    }

    private static bool IsPrivateHost(Uri uri)
    {
        var host = uri.IdnHost.TrimEnd('.');
        if (IPAddress.TryParse(host, out var address))
        {
            return !NetworkAddresses.IsPublic(address);
        }

        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || LocalNameSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            // A single label (http://intranet/) is resolved on the local network.
            || !host.Contains('.', StringComparison.Ordinal);
    }

    private static DomainException Invalid(string message) => new(DomainErrorCodes.InvalidWebhookUrl, message);
}
