namespace PaymentOrchestrator.Web.Api;

// The API's JSON, as the panel reads it. The panel is a client like any other: it keeps its own copy of
// the contracts instead of referencing the API's projects (D-039). Enums travel as their names.

public sealed record SignUpRequest(string MerchantName, string Email, string Password);

public sealed record SignedUp(Guid MerchantId, string MerchantName, string Email, string ApiKey);

public sealed record TokenRequest(string Email, string Password);

public sealed record PanelToken(string AccessToken, DateTimeOffset ExpiresAt, Guid MerchantId, string Email);

public sealed record PaymentSummary(
    Guid Id,
    long Amount,
    string Currency,
    string Status,
    string? StatusReason,
    string? Processor,
    long RefundedAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PaymentPage(IReadOnlyList<PaymentSummary> Items, Guid? NextAfter);

/// <summary>Which payments to list; null filters nothing. Days are UTC, both included.</summary>
public sealed record PaymentQuery(string? Status, DateOnly? From, DateOnly? To, Guid? After);

/// <summary>The API's answer: the value, or why there is none.</summary>
public sealed record ApiResult<T>(T? Value, ApiError? Error)
    where T : class
{
    public static ApiResult<T> Success(T value) => new(value, null);

    public static ApiResult<T> Failure(ApiError error) => new(null, error);
}

public enum ApiError
{
    /// <summary>The API refused the request as invalid (400).</summary>
    Invalid = 1,

    /// <summary>Wrong credentials, or an access token that expired or is no longer valid (401).</summary>
    Unauthorized,

    /// <summary>The email already has an account (409).</summary>
    EmailTaken,

    /// <summary>Too many attempts (429).</summary>
    TooManyRequests,

    /// <summary>The API did not answer, or answered with an error of its own.</summary>
    Unavailable,
}
