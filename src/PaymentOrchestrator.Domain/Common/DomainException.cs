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
}
