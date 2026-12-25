using System.Globalization;
using System.Text;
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

    /// <summary>Minor units as a form field holds them, the way <see cref="TryParseAmount"/> reads them back: 50000 is "500.00".</summary>
    public static string AmountInput(long minorUnits) => (minorUnits / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The discrepancy kinds, for the filter, each with what it means for the merchant (D-034).</summary>
    public static IReadOnlyList<(string Kind, string Name, string Meaning)> DiscrepancyKinds { get; } =
    [
        ("MissingInOurRecords", "Not in our records", "The processor settled a capture or refund the orchestrator did not record."),
        ("MissingInSettlement", "Not settled", "The orchestrator recorded a capture or refund the processor did not settle."),
        ("AmountMismatch", "Different amount", "Both sides know the operation, with a different amount or currency."),
        ("FeeMismatch", "Different fee", "The processor kept a different fee than its agreed rate."),
        ("StatusMismatch", "Captured anyway", "The processor settled a capture of a payment the orchestrator has as not captured, such as voided."),
    ];

    /// <summary>A discrepancy kind as people read it; the code itself if it is a new one.</summary>
    public static string DiscrepancyKind(string kind) =>
        DiscrepancyKinds.FirstOrDefault(known => known.Kind == kind).Name ?? kind;

    /// <summary>Minor units and a currency, or a dash when a side has nothing.</summary>
    public static string MoneyOrNone(long? minorUnits, string? currency) =>
        minorUnits is { } amount && currency is not null ? Money(amount, currency) : "—";

    /// <summary>A processor's fee: "1.90 %", or "2.90 % + 250.00 ARS, 0.30 USD"; a dash when it is not known.</summary>
    public static string Fee(Processor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        if (processor.FeeBasisPoints is not { } basisPoints)
        {
            return "—";
        }

        var percentage = string.Create(CultureInfo.InvariantCulture, $"{basisPoints / 100m:0.00} %");
        return processor.FixedFees.Count == 0
            ? percentage
            : percentage + " + " + string.Join(", ", processor.FixedFees.Select(fee => Money(fee.Amount, fee.Currency)));
    }

    public static string Time(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    /// <summary>A day as a date field sends it, yyyy-MM-dd; an empty field is no day. False when it is not a date.</summary>
    public static bool TryParseDay(string? value, out DateOnly? day)
    {
        day = null;
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        day = parsed;
        return true;
    }

    /// <summary>A rate from 0 to 1 as a percentage, "87.5 %"; a dash when there is none.</summary>
    public static string Rate(decimal? rate) =>
        rate is { } value ? string.Create(CultureInfo.InvariantCulture, $"{value * 100:0.0} %") : "—";

    /// <summary>Milliseconds, "120 ms" or "2.5 s"; a dash when there are none.</summary>
    public static string Latency(long? milliseconds) => milliseconds switch
    {
        null => "—",
        < 1000 => string.Create(CultureInfo.InvariantCulture, $"{milliseconds} ms"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{milliseconds / 1000m:0.#} s"),
    };

    /// <summary>
    /// The badge color of a payment status, by what it asks of the merchant: green is money collected, blue is
    /// held and waiting for a capture, amber is waiting for the processor, red did not go through, violet went back.
    /// </summary>
    public static Tone PaymentTone(string status) => status switch
    {
        "Authorized" => Tone.Info,
        "Captured" => Tone.Success,
        "Unknown" => Tone.Warning,
        "Declined" or "Failed" => Tone.Danger,
        "PartiallyRefunded" or "Refunded" => Tone.Refund,
        _ => Tone.Neutral,
    };

    /// <summary>A processor's circuit: closed takes payments, half open is trying again, open skips it.</summary>
    public static Tone CircuitTone(string circuit) => circuit switch
    {
        "Closed" => Tone.Success,
        "HalfOpen" => Tone.Warning,
        "Open" => Tone.Danger,
        _ => Tone.Neutral,
    };

    /// <summary>Red when money is missing or wrong; amber when only the records or the fee disagree.</summary>
    public static Tone DiscrepancyTone(string kind) => kind switch
    {
        "MissingInSettlement" or "AmountMismatch" or "StatusMismatch" => Tone.Danger,
        _ => Tone.Warning,
    };

    /// <summary>A webhook delivery: green reached the endpoint, blue is still trying, red gave up, gray had nowhere to go.</summary>
    public static Tone DeliveryTone(string status) => status switch
    {
        "Succeeded" => Tone.Success,
        "Pending" => Tone.Info,
        "Failed" => Tone.Danger,
        _ => Tone.Neutral,
    };

    /// <summary>A status code as people read it: "PartiallyRefunded" is "Partially refunded", "insufficient_funds" is "insufficient funds".</summary>
    public static string Words(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var words = new StringBuilder(code.Length + 4);
        for (var i = 0; i < code.Length; i++)
        {
            if (code[i] == '_')
            {
                words.Append(' ');
            }
            else if (i > 0 && char.IsUpper(code[i]))
            {
                words.Append(' ').Append(char.ToLowerInvariant(code[i]));
            }
            else
            {
                words.Append(code[i]);
            }
        }

        return words.ToString();
    }

    /// <summary>
    /// An id's last characters, enough to tell payments apart in a list. Not its first: ids start with their creation
    /// time (version 7), so payments made together share them.
    /// </summary>
    public static string ShortId(Guid id) => "…" + id.ToString()[^8..];

    /// <summary>A count with thousands separators: "1,284".</summary>
    public static string Count(long count) => count.ToString("N0", CultureInfo.InvariantCulture);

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
            (_, "routing.invalid_processors") => "Each rule needs 1 to 5 different processors.",
            (_, "routing.invalid_amount_range") => "The minimum must not be more than the maximum.",
            (_, "routing.amount_range_needs_currency") => "An amount range needs a currency.",
            (_, "routing.too_many_rules") => "At most 20 rules.",
            (_, "routing.unknown_processor") => "One of the processors no longer exists. Reload the page.",
            (_, "routing.processor_does_not_accept_currency") => "A processor does not accept its rule's currency.",
            (_, "webhook.invalid_url") => "Use an https URL on a public host: addresses on private networks, such as localhost, are refused.",
            (_, "webhook.delivery_pending") => "This event is still being delivered: it goes out on its own.",
            (_, "webhook.no_endpoint") => "Set an endpoint first: there is nowhere to deliver the event.",
            (_, "concurrency_conflict") => "The payment changed at the same moment. Reload the page and try again.",
            (ApiError.Unauthorized, _) => "The email or the password is wrong.",
            (ApiError.TooManyRequests, _) => "Too many attempts. Wait a minute and try again.",
            (ApiError.Invalid, _) => "Check the fields and try again.",
            (ApiError.NotFound, _) => "That payment does not exist.",
            _ => "The service is not available right now. Try again in a moment.",
        };
    }
}

/// <summary>A badge's color, as a class of the stylesheet (<c>tone-info</c>…): each has a light and a dark version.</summary>
public enum Tone
{
    Neutral,
    Info,
    Success,
    Warning,
    Danger,
    Refund,
}
