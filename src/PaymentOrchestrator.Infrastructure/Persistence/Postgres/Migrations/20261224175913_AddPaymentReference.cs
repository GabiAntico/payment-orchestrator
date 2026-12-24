using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261224175913_AddPaymentReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Reference",
            table: "Payments",
            type: "character varying(64)",
            unicode: false,
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Reference",
            table: "PaymentEvents",
            type: "character varying(64)",
            unicode: false,
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Payments_MerchantId_Reference",
            table: "Payments",
            columns: new[] { "MerchantId", "Reference" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Payments_MerchantId_Reference",
            table: "Payments");

        migrationBuilder.DropColumn(
            name: "Reference",
            table: "Payments");

        migrationBuilder.DropColumn(
            name: "Reference",
            table: "PaymentEvents");
    }
}
