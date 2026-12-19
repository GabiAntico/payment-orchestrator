using System.Globalization;
using System.Text;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Application.Reconciliation;

public enum SettlementLineType
{
    /// <summary>Money collected: the processor pays it out, less its fee.</summary>
    Capture = 1,

    /// <summary>Money returned to the cardholder.</summary>
    Refund,
}

/// <summary>One money movement a processor settled on a day (D-033).</summary>
/// <param name="Reference">The processor's own id for the operation.</param>
/// <param name="AuthorizationId">The authorization it belongs to: the attempt id the orchestrator sent, its <c>ProcessorReference</c>.</param>
/// <param name="Amount">In minor units, always positive: the type says which way the money moved.</param>
/// <param name="Fee">What the processor kept, in minor units of the same currency; 0 for refunds.</param>
public sealed record SettlementLine(
    Guid Reference, Guid AuthorizationId, SettlementLineType Type, long Amount, Currency Currency, long Fee, DateTimeOffset SettledAt);

/// <summary>
/// The daily settlement file of a processor, as CSV (D-033): a header, then one line per capture or refund
/// it settled that day, in UTC. The contract between the processors and the reconciliation, so it is
/// strict: any line that does not follow it is an error, never skipped.
/// </summary>
public static class SettlementFile
{
    public const string Header = "reference,authorization_id,type,amount,currency,fee,settled_at";

    private const int FieldCount = 7;

    public static string Format(IEnumerable<SettlementLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var file = new StringBuilder(Header).Append('\n');
        foreach (var line in lines)
        {
            file.Append(CultureInfo.InvariantCulture, $"{line.Reference},{line.AuthorizationId},{TypeName(line.Type)},{line.Amount},")
                .Append(CultureInfo.InvariantCulture, $"{line.Currency},{line.Fee},{line.SettledAt.ToUniversalTime():yyyy-MM-ddTHH:mm:ss.fffffffZ}\n");
        }

        return file.ToString();
    }

    /// <exception cref="FormatException">The file does not follow the format; the message names the line.</exception>
    public static IReadOnlyList<SettlementLine> Parse(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var rows = file.ReplaceLineEndings("\n").Split('\n');
        if (rows[0] != Header)
        {
            throw new FormatException($"Line 1: expected the header \"{Header}\".");
        }

        var lines = new List<SettlementLine>();
        for (var index = 1; index < rows.Length; index++)
        {
            // Only the final line break may leave an empty row.
            if (rows[index].Length == 0 && index == rows.Length - 1)
            {
                break;
            }

            lines.Add(ParseLine(rows[index], index + 1));
        }

        return lines;
    }

    private static SettlementLine ParseLine(string row, int number)
    {
        var fields = row.Split(',');
        if (fields.Length != FieldCount)
        {
            throw Invalid(number, $"expected {FieldCount} fields, found {fields.Length}");
        }

        var type = fields[2] switch
        {
            "capture" => SettlementLineType.Capture,
            "refund" => SettlementLineType.Refund,
            _ => throw Invalid(number, $"unknown type \"{fields[2]}\""),
        };

        return new SettlementLine(
            Guid.TryParse(fields[0], out var reference) ? reference : throw Invalid(number, "the reference is not a UUID"),
            Guid.TryParse(fields[1], out var authorization) ? authorization : throw Invalid(number, "the authorization id is not a UUID"),
            type,
            MinorUnits(fields[3], number, "amount"),
            Enum.TryParse<Currency>(fields[4], ignoreCase: false, out var currency) && Enum.IsDefined(currency) && !int.TryParse(fields[4], out _)
                ? currency
                : throw Invalid(number, $"unknown currency \"{fields[4]}\""),
            MinorUnits(fields[5], number, "fee"),
            DateTimeOffset.TryParseExact(fields[6], "yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var settledAt)
                ? settledAt.ToUniversalTime()
                : throw Invalid(number, "settled_at is not a UTC timestamp"));
    }

    private static long MinorUnits(string field, int number, string name) =>
        long.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw Invalid(number, $"the {name} is not a whole number of minor units");

    private static string TypeName(SettlementLineType type) => type switch
    {
        SettlementLineType.Capture => "capture",
        SettlementLineType.Refund => "refund",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    private static FormatException Invalid(int number, string problem) => new($"Line {number}: {problem}.");
}
