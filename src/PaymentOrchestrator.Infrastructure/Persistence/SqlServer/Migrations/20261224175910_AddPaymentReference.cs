using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261224175910_AddPaymentReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Reference",
            table: "Payments",
            type: "varchar(64)",
            unicode: false,
            maxLength: 64,
            nullable: true,
            collation: "Latin1_General_100_BIN2");

        migrationBuilder.AddColumn<string>(
            name: "Reference",
            table: "PaymentEvents",
            type: "varchar(64)",
            unicode: false,
            maxLength: 64,
            nullable: true,
            collation: "Latin1_General_100_BIN2");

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
