using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261220002448_AddAttemptDurations : Migration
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
            UPDATE "PaymentAttempts"
            SET "DurationMs" = GREATEST(0, FLOOR(EXTRACT(EPOCH FROM ("CompletedAt" - "StartedAt")) * 1000))::bigint
            WHERE "CompletedAt" IS NOT NULL;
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
