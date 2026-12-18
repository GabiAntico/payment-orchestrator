namespace PaymentOrchestrator.Application.Webhooks;

/// <summary>The webhook settings, in the <c>Webhooks</c> section (D-029).</summary>
public sealed class WebhookOptions
{
    public const string SectionName = "Webhooks";

    /// <summary>Plain http URLs. Only for local development: deliveries carry payment data.</summary>
    public bool AllowHttp { get; set; }

    /// <summary>
    /// Hosts on private networks: localhost, 10.0.0.0/8, the cloud metadata address and the like. Only for
    /// local development, to receive webhooks on the same machine; elsewhere it would open the server
    /// to SSRF.
    /// </summary>
    public bool AllowPrivateNetworks { get; set; }
}
