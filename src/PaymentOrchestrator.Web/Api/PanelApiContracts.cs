namespace PaymentOrchestrator.Web.Api;

// The API's JSON, as the panel reads it. The panel is a client like any other: it keeps its own copy of
// the contracts instead of referencing the API's projects (D-039). Enums travel as their names.

public sealed record SignUpRequest(string MerchantName, string Email, string Password);

public sealed record SignedUp(Guid MerchantId, string MerchantName, string Email, string ApiKey);

public sealed record TokenRequest(string Email, string Password);

public sealed record PanelToken(string AccessToken, DateTimeOffset ExpiresAt, Guid MerchantId, string Email);

public sealed record PaymentSummary(
    Guid Id,
    string? Reference,
    long Amount,
    string Currency,
    string Status,
    string? StatusReason,
    string? Processor,
    long RefundedAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PaymentPage(IReadOnlyList<PaymentSummary> Items, Guid? NextAfter);

public sealed record PaymentDetail(
    Guid Id,
    string? Reference,
    long Amount,
    string Currency,
    string Status,
    string? StatusReason,
    string? Processor,
    string PaymentMethodToken,
    long RefundedAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? AuthorizedAt,
    DateTimeOffset? AuthorizationExpiresAt,
    DateTimeOffset? CapturedAt,
    IReadOnlyList<PaymentAttempt> Attempts,
    IReadOnlyList<PaymentRefund> Refunds)
{
    /// <summary>Only a captured payment, with something left, can be refunded.</summary>
    public bool IsRefundable => Status is "Captured" or "PartiallyRefunded";

    public long LeftToRefund => Amount - RefundedAmount;
}

/// <param name="ProcessorPaymentId">The processor's own id for the payment; null when it gave none.</param>
public sealed record PaymentAttempt(
    int Number, string Processor, string? Outcome, string? Reason, string? ProcessorPaymentId, DateTimeOffset StartedAt, long? DurationMs);

public sealed record PaymentRefund(Guid Id, long Amount, string Currency, DateTimeOffset CreatedAt);

public sealed record PaymentEvent(Guid Id, string Type, int Number, DateTimeOffset OccurredAt);

public sealed record RefundRequest(long Amount, string Currency);

public sealed record Refund(Guid Id, long Amount, string Currency, string PaymentStatus, long PaymentRefundedAmount);

/// <summary>A processor payments can go to (<c>GET /api/v1/processors</c>).</summary>
/// <param name="FeeBasisPoints">Null when the orchestrator does not know what it charges.</param>
/// <param name="TakesOnlyOwnTokens">It takes the payments made with its own card form, and only those: rules cannot name it.</param>
public sealed record Processor(
    string Name,
    IReadOnlyList<string> Currencies,
    int? FeeBasisPoints,
    IReadOnlyList<FixedFee> FixedFees,
    string Circuit,
    bool TakesOnlyOwnTokens = false)
{
    public bool Accepts(string currency) => Currencies.Contains(currency, StringComparer.Ordinal);
}

public sealed record FixedFee(long Amount, string Currency);

/// <summary>A routing rule as the API has it: a null condition matches every payment. Amounts in minor units.</summary>
public sealed record RoutingRule(string? Currency, long? MinAmount, long? MaxAmount, IReadOnlyList<string> Processors);

/// <param name="ETag">The rules' revision, from the <c>ETag</c> header: sent back as <c>If-Match</c> when saving (D-041).</param>
public sealed record RoutingRules(IReadOnlyList<RoutingRule> Rules, DateTimeOffset? UpdatedAt)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ETag { get; init; }
}

public sealed record ReplaceRoutingRulesRequest(IReadOnlyList<RoutingRule> Rules);

/// <summary>How each processor did with the merchant's payments created on these UTC days (D-042).</summary>
public sealed record ProcessorMetricsReport(DateOnly From, DateOnly To, IReadOnlyList<ProcessorMetrics> Processors);

public sealed record ProcessorMetrics(
    string Processor,
    long Attempts,
    long Approved,
    long Declined,
    long Unavailable,
    long TimedOut,
    long Errors,
    long Pending,
    long Failovers,
    decimal? ApprovalRate,
    decimal? FailureRate,
    long? AverageLatencyMs,
    long? P95LatencyMs,
    IReadOnlyList<LatencyBucket> Latency);

/// <summary>Answers that took more than <paramref name="OverMs"/> and at most <paramref name="UpToMs"/> (no limit when null).</summary>
public sealed record LatencyBucket(long OverMs, long? UpToMs, long Count);

/// <summary>A difference between a processor's settlement file and the orchestrator's records, about one payment (D-034).</summary>
public sealed record Discrepancy(
    Guid Id,
    Guid PaymentId,
    string Processor,
    DateOnly Day,
    string Kind,
    string Operation,
    Guid? ProcessorReference,
    long? ProcessorAmount,
    string? ProcessorCurrency,
    long? OurAmount,
    string? OurCurrency,
    long? ProcessorFee,
    long? ExpectedFee,
    string? OurStatus,
    DateTimeOffset ReconciledAt);

public sealed record DiscrepancyPage(IReadOnlyList<Discrepancy> Items, Guid? NextAfter);

/// <summary>Which discrepancies to list; null filters nothing. Settlement days are UTC, both included.</summary>
public sealed record DiscrepancyQuery(string? Kind, string? Processor, DateOnly? From, DateOnly? To, Guid? After);

/// <summary>Which payments to list; null filters nothing. Days are UTC, both included; the reference matches exactly.</summary>
public sealed record PaymentQuery(string? Status, DateOnly? From, DateOnly? To, Guid? After, string? Reference = null);

/// <summary>
/// The API's answer: the value, or why there is none, with the problem's <c>code</c> when the API sent one (for
/// example <c>payment.refund_exceeds_captured_amount</c>).
/// </summary>
/// <summary>Where the merchant receives its payment events. <paramref name="Secret"/> comes only in the answer that creates it.</summary>
public sealed record WebhookEndpoint(string Url, string? Secret, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record SetWebhookEndpointRequest(string Url);

/// <summary>How the delivery of one payment event is going: Pending, Succeeded, Failed or Skipped.</summary>
public sealed record WebhookDelivery(
    Guid EventId,
    Guid PaymentId,
    string Type,
    string Status,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? LastAttemptAt,
    int? LastResponseStatus,
    string? LastError,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset CreatedAt);

public sealed record WebhookDeliveryPage(IReadOnlyList<WebhookDelivery> Items, Guid? NextAfter);

/// <summary>An answer with nothing in it (204), such as a deletion's.</summary>
public sealed record Done
{
    private Done()
    {
    }

    public static Done Value { get; } = new();
}

public sealed record ApiResult<T>(T? Value, ApiError? Error, string? Code = null)
    where T : class
{
    public static ApiResult<T> Success(T value) => new(value, null);

    public static ApiResult<T> Failure(ApiError error, string? code = null) => new(null, error, code);
}

public enum ApiError
{
    /// <summary>The API refused the request as invalid (400).</summary>
    Invalid = 1,

    /// <summary>Wrong credentials, or an access token that expired or is no longer valid (401).</summary>
    Unauthorized,

    /// <summary>Not one of the merchant's (404).</summary>
    NotFound,

    /// <summary>Refused because of the current state, such as an email that has an account (409).</summary>
    Conflict,

    /// <summary>Changed since it was read: someone saved another version in the meantime (412).</summary>
    Stale,

    /// <summary>A broken business rule, such as refunding more than what is left (422).</summary>
    Unprocessable,

    /// <summary>Too many attempts (429).</summary>
    TooManyRequests,

    /// <summary>The API did not answer, a processor did not confirm (503), or the API failed on its own.</summary>
    Unavailable,
}

/// <summary>The merchant's activity over some UTC days, both included (D-048).</summary>
/// <param name="ApprovalRate">Approved ÷ (approved + declined) payments, from 0 to 1; null with no issuer's answer.</param>
public sealed record Overview(
    DateOnly From,
    DateOnly To,
    long Payments,
    IReadOnlyList<StatusCount> Statuses,
    decimal? ApprovalRate,
    IReadOnlyList<CurrencyVolume> Volumes,
    long Discrepancies);

public sealed record StatusCount(string Status, long Count);

/// <summary>A currency's money, in minor units: held (authorized, not captured yet), captured and refunded.</summary>
public sealed record CurrencyVolume(string Currency, long Held, long Captured, long Refunded);
