using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261219163527_AddPaymentsListIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Payments_MerchantId",
            table: "Payments");

        migrationBuilder.CreateIndex(
            name: "IX_Payments_MerchantId_CreatedAt_Id",
            table: "Payments",
            columns: new[] { "MerchantId", "CreatedAt", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Payments_MerchantId_CreatedAt_Id",
            table: "Payments");

        migrationBuilder.CreateIndex(
            name: "IX_Payments_MerchantId",
            table: "Payments",
            column: "MerchantId");
    }
}
