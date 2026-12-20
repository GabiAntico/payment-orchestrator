using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261220002445_AddAttemptDurations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "DurationMs",
            table: "PaymentAttempts",
            type: "bigint",
            nullable: true);

        // The attempts that already answered get their duration from the two times they have (D-042).
        migrationBuilder.Sql("""
            UPDATE [PaymentAttempts]
            SET [DurationMs] = CASE WHEN [CompletedAt] < [StartedAt] THEN 0 ELSE DATEDIFF_BIG(millisecond, [StartedAt], [CompletedAt]) END
            WHERE [CompletedAt] IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DurationMs",
            table: "PaymentAttempts");
    }
}
