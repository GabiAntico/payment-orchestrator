namespace PaymentOrchestrator.Domain.Webhooks;

public enum WebhookDeliveryStatus
{
    /// <summary>Waiting for its next attempt.</summary>
    Pending = 1,

    /// <summary>The merchant's endpoint answered 2xx.</summary>
    Succeeded,

    /// <summary>Every attempt failed: no more are made on their own (a dead delivery).</summary>
    Failed,

    /// <summary>The merchant had no webhook endpoint when it was due.</summary>
    Skipped,
}
