namespace PaymentOrchestrator.Domain.Common;

/// <summary>
/// The ISO 4217 currencies the orchestrator accepts. The values are the ISO numeric codes, so the
/// default value (0) is not a currency and is rejected by <see cref="Money"/>.
/// </summary>
public enum Currency
{
    /// <summary>Argentine peso.</summary>
    ARS = 32,

    /// <summary>US dollar.</summary>
    USD = 840,
}
