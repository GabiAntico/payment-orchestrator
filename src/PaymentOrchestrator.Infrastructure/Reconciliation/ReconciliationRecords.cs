using System.Globalization;
using Dapper;
using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Reconciliation;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Reconciliation;

/// <summary>
/// The orchestrator's side of a reconciliation, read with Dapper (D-034): plain set-based queries that return
/// flat rows, with no entities to track. The SQL is written to run unchanged on SQL Server and PostgreSQL:
/// identifiers in double quotes, named parameters, and no timestamps in the results (the two providers
/// return them as different types). The one exception is a list of ids, written as each provider takes it.
/// </summary>
internal sealed class ReconciliationRecords(PaymentOrchestratorDbContext context) : IReconciliationRecords
{
    // Well under SQL Server's limit of 2,100 parameters per command.
    private const int MaxIdsPerQuery = 1000;

    private const string CapturesSql = """
        SELECT "Id" AS "PaymentId", "MerchantId", "ProcessorReference" AS "AuthorizationId", "Amount", "Currency",
               CASE WHEN "CapturedAt" >= @DayStart AND "CapturedAt" < @DayEnd THEN 1 ELSE 0 END AS "OnDay"
        FROM "Payments"
        WHERE "Processor" = @Processor AND "ProcessorReference" IS NOT NULL
          AND "CapturedAt" >= @From AND "CapturedAt" < @To
        """;

    private const string RefundsSql = """
        SELECT p."Id" AS "PaymentId", p."MerchantId", p."ProcessorReference" AS "AuthorizationId", r."Amount", r."Currency",
               CASE WHEN r."CreatedAt" >= @DayStart AND r."CreatedAt" < @DayEnd THEN 1 ELSE 0 END AS "OnDay"
        FROM "PaymentRefunds" r
        JOIN "Payments" p ON p."Id" = r."PaymentId"
        WHERE p."Processor" = @Processor AND p."ProcessorReference" IS NOT NULL
          AND r."CreatedAt" >= @From AND r."CreatedAt" < @To
        """;

    private const string PaymentsSql = """
        SELECT "Id" AS "PaymentId", "MerchantId", "ProcessorReference" AS "AuthorizationId", "Status"
        FROM "Payments"
        WHERE "Processor" = @Processor AND "ProcessorReference" {0}
        """;

    // Dapper expands a list into one parameter per item on SQL Server; Npgsql takes it whole, as an array.
    private string PaymentsQuery => string.Format(
        CultureInfo.InvariantCulture,
        PaymentsSql,
        context.Database.IsNpgsql() ? "= ANY(@AuthorizationIds)" : "IN @AuthorizationIds");

    public Task<IReadOnlyList<RecordedOperation>> CapturesAsync(string processor, ReconciliationWindow window, CancellationToken cancellationToken) =>
        OperationsAsync(CapturesSql, processor, window, cancellationToken);

    public Task<IReadOnlyList<RecordedOperation>> RefundsAsync(string processor, ReconciliationWindow window, CancellationToken cancellationToken) =>
        OperationsAsync(RefundsSql, processor, window, cancellationToken);

    public async Task<IReadOnlyList<KnownPayment>> PaymentsAsync(
        string processor, IReadOnlyCollection<Guid> authorizationIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorizationIds);
        var payments = new List<KnownPayment>();
        foreach (var chunk in authorizationIds.Chunk(MaxIdsPerQuery))
        {
            var rows = await context.Database.GetDbConnection().QueryAsync<PaymentRow>(
                new CommandDefinition(PaymentsQuery, new { Processor = processor, AuthorizationIds = chunk }, cancellationToken: cancellationToken));
            payments.AddRange(rows.Select(row =>
                new KnownPayment(row.PaymentId, row.MerchantId, row.AuthorizationId, Enum.Parse<PaymentStatus>(row.Status))));
        }

        return payments;
    }

    private async Task<IReadOnlyList<RecordedOperation>> OperationsAsync(
        string sql, string processor, ReconciliationWindow window, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(window);
        var parameters = new { Processor = processor, window.From, window.DayStart, window.DayEnd, window.To };
        var rows = await context.Database.GetDbConnection().QueryAsync<OperationRow>(
            new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));

        return [.. rows.Select(row => new RecordedOperation(
            row.PaymentId, row.MerchantId, row.AuthorizationId, new Money(row.Amount, (Currency)row.Currency), row.OnDay == 1))];
    }

    // Rows as the queries return them: Dapper sets the properties by column name.
    private sealed class OperationRow
    {
        public Guid PaymentId { get; set; }

        public Guid MerchantId { get; set; }

        public Guid AuthorizationId { get; set; }

        public long Amount { get; set; }

        public int Currency { get; set; }

        public int OnDay { get; set; }
    }

    private sealed class PaymentRow
    {
        public Guid PaymentId { get; set; }

        public Guid MerchantId { get; set; }

        public Guid AuthorizationId { get; set; }

        public string Status { get; set; } = string.Empty;
    }
}
