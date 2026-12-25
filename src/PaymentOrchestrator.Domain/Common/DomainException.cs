namespace PaymentOrchestrator.Domain.Common;

/// <summary>
/// A business rule was broken. <see cref="Code"/> is stable and machine-readable, so the API can
/// return it to clients; the message is for people.
/// </summary>
public class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>The codes of <see cref="DomainException"/>, one per broken rule.</summary>
public static class DomainErrorCodes
{
    public const string CurrencyMismatch = "money.currency_mismatch";
    public const string NegativeAmount = "money.negative_amount";
    public const string InvalidPaymentAmount = "payment.invalid_amount";
    public const string InvalidPaymentTransition = "payment.invalid_transition";
    public const string AuthorizationExpired = "payment.authorization_expired";
    public const string AuthorizationNotYetExpired = "payment.authorization_not_yet_expired";
    public const string RefundExceedsCapturedAmount = "payment.refund_exceeds_captured_amount";
    public const string InvalidRoutingProcessors = "routing.invalid_processors";
    public const string InvalidAmountRange = "routing.invalid_amount_range";
    public const string AmountRangeNeedsCurrency = "routing.amount_range_needs_currency";
    public const string TooManyRoutingRules = "routing.too_many_rules";
    public const string UnknownProcessor = "routing.unknown_processor";
    public const string ProcessorTakesOnlyItsOwnTokens = "routing.processor_takes_only_its_own_tokens";
    public const string ProcessorDoesNotAcceptCurrency = "routing.processor_does_not_accept_currency";
    public const string InvalidWebhookUrl = "webhook.invalid_url";
    public const string WebhookDeliveryPending = "webhook.delivery_pending";
    public const string NoWebhookEndpoint = "webhook.no_endpoint";
    public const string EmailTaken = "account.email_taken";
}
