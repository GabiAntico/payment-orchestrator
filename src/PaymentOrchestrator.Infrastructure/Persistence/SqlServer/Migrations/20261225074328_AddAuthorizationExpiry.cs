using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261225074328_AddAuthorizationExpiry : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Payments_Status_AuthorizedAt",
            table: "Payments");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "AuthorizationExpiresAt",
            table: "Payments",
            type: "datetimeoffset",
            nullable: true);

        // Until now every authorization lasted 7 days (D-056).
        migrationBuilder.Sql("""
            UPDATE [Payments]
            SET [AuthorizationExpiresAt] = DATEADD(day, 7, [AuthorizedAt])
            WHERE [AuthorizedAt] IS NOT NULL;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_Payments_Status_AuthorizationExpiresAt",
            table: "Payments",
            columns: new[] { "Status", "AuthorizationExpiresAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Payments_Status_AuthorizationExpiresAt",
            table: "Payments");

        migrationBuilder.DropColumn(
            name: "AuthorizationExpiresAt",
            table: "Payments");

        migrationBuilder.CreateIndex(
            name: "IX_Payments_Status_AuthorizedAt",
            table: "Payments",
            columns: new[] { "Status", "AuthorizedAt" });
    }
}
