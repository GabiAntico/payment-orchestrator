using System.Globalization;
using PaymentOrchestrator.Web.Api;

namespace PaymentOrchestrator.Web;

/// <summary>How the panel shows the API's values.</summary>
public static class Display
{
    /// <summary>Every payment status, in lifecycle order, for the list's filter.</summary>
    public static readonly IReadOnlyList<string> PaymentStatuses =
        ["Pending", "Authorized", "Declined", "Failed", "Unknown", "Captured", "Voided", "Expired", "PartiallyRefunded", "Refunded"];

    /// <summary>Minor units as an amount: 1050 USD is "10.50 USD". Both supported currencies have two decimals.</summary>
    public static string Money(long minorUnits, string currency) =>
        string.Create(CultureInfo.InvariantCulture, $"{minorUnits / 100m:N2} {currency}");

    public static string Time(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>What to tell the person when the API refused or could not answer.</summary>
    public static string Error(ApiError? error) => error switch
    {
        ApiError.Unauthorized => "The email or the password is wrong.",
        ApiError.EmailTaken => "That email already has an account. Sign in instead.",
        ApiError.TooManyRequests => "Too many attempts. Wait a minute and try again.",
        ApiError.Invalid => "Check the fields and try again.",
        _ => "The service is not available right now. Try again in a moment.",
    };
}
