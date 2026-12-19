using System.Globalization;
using PaymentOrchestrator.Web.Api;

namespace PaymentOrchestrator.Web;

/// <summary>How the panel shows the API's values.</summary>
public static class Display
{
    /// <summary>The largest amount <see cref="TryParseAmount"/> accepts: far above any payment, far below what a long holds in minor units.</summary>
    public const decimal MaxAmount = 1_000_000_000_000m;

    /// <summary>Every payment status, in lifecycle order, for the list's filter.</summary>
    public static readonly IReadOnlyList<string> PaymentStatuses =
        ["Pending", "Authorized", "Declined", "Failed", "Unknown", "Captured", "Voided", "Expired", "PartiallyRefunded", "Refunded"];

    /// <summary>Minor units as an amount: 1050 USD is "10.50 USD". Both supported currencies have two decimals.</summary>
    public static string Money(long minorUnits, string currency) =>
        string.Create(CultureInfo.InvariantCulture, $"{minorUnits / 100m:N2} {currency}");

    /// <summary>
    /// An amount a person typed, such as "2.50" or "3", as minor units (250, 300): positive, with at most two
    /// decimals, a point as the separator. False for anything else, so nothing is rounded silently.
    /// </summary>
    public static bool TryParseAmount(string? text, out long minorUnits)
    {
        minorUnits = 0;
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0 || amount > MaxAmount || decimal.Round(amount, 2) != amount)
        {
            return false;
        }

        minorUnits = (long)(amount * 100);
        return true;
    }

    public static string Time(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>What to tell the person when the API refused or could not answer: by the problem's code first.</summary>
    public static string Error<T>(ApiResult<T> result)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(result);
        return (result.Error, result.Code) switch
        {
            (_, "account.email_taken") => "That email already has an account. Sign in instead.",
            (_, "payment.refund_exceeds_captured_amount") => "That is more than what is left to refund.",
            (_, "payment.invalid_transition") => "This payment cannot be refunded in its current status. Reload the page.",
            (_, "idempotency.key_in_use") => "This refund is still being processed. Try again in a moment: the same refund will not happen twice.",
            (_, "idempotency.key_reused") => "This form already made a refund, listed below. Check it before refunding more: sending the form again makes a new refund.",
            (_, "processor_unavailable") => "The processor did not confirm the refund. Try again: the same refund will not happen twice.",
            (_, "concurrency_conflict") => "The payment changed at the same moment. Reload the page and try again.",
            (ApiError.Unauthorized, _) => "The email or the password is wrong.",
            (ApiError.TooManyRequests, _) => "Too many attempts. Wait a minute and try again.",
            (ApiError.Invalid, _) => "Check the fields and try again.",
            (ApiError.NotFound, _) => "That payment does not exist.",
            _ => "The service is not available right now. Try again in a moment.",
        };
    }
}
