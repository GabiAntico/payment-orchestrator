namespace PaymentOrchestrator.Domain.Payments;

/// <summary>The lifecycle of a payment (see docs/PRODUCT.md).</summary>
public enum PaymentStatus
{
    /// <summary>Created; no processor has answered yet.</summary>
    Pending = 1,

    /// <summary>The processor reserved the funds; they can be captured or released.</summary>
    Authorized,

    /// <summary>The issuer refused the payment. Final.</summary>
    Declined,

    /// <summary>No processor could process it. Final; nothing was charged.</summary>
    Failed,

    /// <summary>A processor may or may not have charged it (for example, a timeout). Resolved later.</summary>
    Unknown,

    /// <summary>The authorized funds were collected.</summary>
    Captured,

    /// <summary>The authorization was released before capture. Final.</summary>
    Voided,

    /// <summary>The authorization was not captured in time. Final.</summary>
    Expired,

    /// <summary>Part of the captured amount was returned.</summary>
    PartiallyRefunded,

    /// <summary>The whole captured amount was returned. Final.</summary>
    Refunded,
}
