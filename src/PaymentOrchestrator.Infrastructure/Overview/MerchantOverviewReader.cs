using Dapper;
using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Overview;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Domain.Reconciliation;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Overview;

/// <summary>
/// The overview's totals (D-048): the payments in one grouped query with Dapper, as the processor metrics (D-042), so
/// a row per status and currency comes back however many payments there are; the discrepancies counted with EF Core.
/// </summary>
internal sealed class MerchantOverviewReader(PaymentOrchestratorDbContext context) : IMerchantOverviewReader
{
    // Found by the (MerchantId, CreatedAt, Id) index. The same SQL runs on SQL Server and PostgreSQL.
    private const string PaymentsSql = """
        SELECT p."Status", p."Currency",
               COUNT(*) AS "Count",
               SUM(p."Amount") AS "Amount",
               SUM(p."RefundedAmount") AS "Refunded"
        FROM "Payments" p
        WHERE p."MerchantId" = @MerchantId AND p."CreatedAt" >= @From AND p."CreatedAt" < @To
        GROUP BY p."Status", p."Currency"
        """;

    public async Task<IReadOnlyList<PaymentTotals>> ReadPaymentsAsync(
        Guid merchantId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var rows = await context.Database.GetDbConnection().QueryAsync<Row>(
            new CommandDefinition(PaymentsSql, new { MerchantId = merchantId, From = from, To = to }, cancellationToken: cancellationToken));

        // Statuses are stored by name, currencies by their ISO number (PaymentConfiguration).
        return [.. rows.Select(row => new PaymentTotals(
            Enum.Parse<PaymentStatus>(row.Status), (Currency)row.Currency, row.Count, row.Amount, row.Refunded))];
    }

    public Task<long> CountDiscrepanciesAsync(Guid merchantId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        (from discrepancy in context.Set<Discrepancy>()
         join run in context.Set<ReconciliationRun>() on discrepancy.RunId equals run.Id
         where discrepancy.MerchantId == merchantId && run.Day >= @from && run.Day <= @to
         select discrepancy.Id).LongCountAsync(cancellationToken);

    // The row as the query returns it: Dapper widens SQL Server's int counts, and narrows PostgreSQL's numeric sums.
    private sealed class Row
    {
        public string Status { get; set; } = string.Empty;

        public int Currency { get; set; }

        public long Count { get; set; }

        public long Amount { get; set; }

        public long Refunded { get; set; }
    }
}
