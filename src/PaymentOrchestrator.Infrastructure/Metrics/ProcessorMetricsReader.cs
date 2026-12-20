using Dapper;
using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Metrics;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Metrics;

/// <summary>
/// The processor metrics, counted by the database with Dapper (D-042): one grouped query that returns a row per
/// processor, however many attempts there are. Like the reconciliation's queries (D-034), the SQL runs unchanged
/// on SQL Server and PostgreSQL: identifiers in double quotes, named parameters, CASE inside SUM.
/// </summary>
internal sealed class ProcessorMetricsReader(PaymentOrchestratorDbContext context) : IProcessorMetricsReader
{
    // The payments are found by the (MerchantId, CreatedAt, Id) index, their attempts by (PaymentId, Number).
    // The latency columns are cumulative, one per bound of ProcessorMetrics.LatencyBoundsMs.
    // The outcomes are stored by name (PaymentAttemptConfiguration): nameof keeps the SQL in step with the enum.
    private const string Sql = $$"""
        SELECT a."Processor",
               COUNT(*) AS "Attempts",
               SUM(CASE WHEN a."Outcome" = '{{nameof(AttemptOutcome.Approved)}}' THEN 1 ELSE 0 END) AS "Approved",
               SUM(CASE WHEN a."Outcome" = '{{nameof(AttemptOutcome.Declined)}}' THEN 1 ELSE 0 END) AS "Declined",
               SUM(CASE WHEN a."Outcome" = '{{nameof(AttemptOutcome.Unavailable)}}' THEN 1 ELSE 0 END) AS "Unavailable",
               SUM(CASE WHEN a."Outcome" = '{{nameof(AttemptOutcome.Timeout)}}' THEN 1 ELSE 0 END) AS "TimedOut",
               SUM(CASE WHEN a."Outcome" = '{{nameof(AttemptOutcome.Error)}}' THEN 1 ELSE 0 END) AS "Errors",
               SUM(CASE WHEN a."Outcome" IS NULL THEN 1 ELSE 0 END) AS "Pending",
               SUM(CASE WHEN a."Number" > 1 THEN 1 ELSE 0 END) AS "Failovers",
               COUNT(a."DurationMs") AS "Answered",
               COALESCE(SUM(a."DurationMs"), 0) AS "TotalDurationMs",
               MAX(a."DurationMs") AS "MaxDurationMs",
               SUM(CASE WHEN a."DurationMs" <= 100 THEN 1 ELSE 0 END) AS "Within100",
               SUM(CASE WHEN a."DurationMs" <= 250 THEN 1 ELSE 0 END) AS "Within250",
               SUM(CASE WHEN a."DurationMs" <= 500 THEN 1 ELSE 0 END) AS "Within500",
               SUM(CASE WHEN a."DurationMs" <= 1000 THEN 1 ELSE 0 END) AS "Within1000",
               SUM(CASE WHEN a."DurationMs" <= 2500 THEN 1 ELSE 0 END) AS "Within2500",
               SUM(CASE WHEN a."DurationMs" <= 5000 THEN 1 ELSE 0 END) AS "Within5000"
        FROM "Payments" p
        JOIN "PaymentAttempts" a ON a."PaymentId" = p."Id"
        WHERE p."MerchantId" = @MerchantId AND p."CreatedAt" >= @From AND p."CreatedAt" < @To
        GROUP BY a."Processor"
        """;

    public async Task<IReadOnlyList<ProcessorAttemptCounts>> ReadAsync(
        Guid merchantId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var rows = await context.Database.GetDbConnection().QueryAsync<Row>(
            new CommandDefinition(Sql, new { MerchantId = merchantId, From = from, To = to }, cancellationToken: cancellationToken));

        return [.. rows.Select(row => new ProcessorAttemptCounts(
            row.Processor,
            row.Attempts,
            row.Approved,
            row.Declined,
            row.Unavailable,
            row.TimedOut,
            row.Errors,
            row.Pending,
            row.Failovers,
            row.Answered,
            row.TotalDurationMs,
            row.MaxDurationMs,
            [row.Within100, row.Within250, row.Within500, row.Within1000, row.Within2500, row.Within5000]))];
    }

    // The row as the query returns it: Dapper sets the properties by column name, and widens the counts SQL
    // Server returns as int.
    private sealed class Row
    {
        public string Processor { get; set; } = string.Empty;

        public long Attempts { get; set; }

        public long Approved { get; set; }

        public long Declined { get; set; }

        public long Unavailable { get; set; }

        public long TimedOut { get; set; }

        public long Errors { get; set; }

        public long Pending { get; set; }

        public long Failovers { get; set; }

        public long Answered { get; set; }

        public long TotalDurationMs { get; set; }

        public long? MaxDurationMs { get; set; }

        public long Within100 { get; set; }

        public long Within250 { get; set; }

        public long Within500 { get; set; }

        public long Within1000 { get; set; }

        public long Within2500 { get; set; }

        public long Within5000 { get; set; }
    }
}
