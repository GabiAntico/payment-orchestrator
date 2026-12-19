using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261219134220_AddReconciliationRuns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReconciliationRuns",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Processor = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                Day = table.Column<DateOnly>(type: "date", nullable: false),
                SettlementLines = table.Column<int>(type: "int", nullable: false),
                Matched = table.Column<int>(type: "int", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReconciliationRuns", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ReconciliationDiscrepancies",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kind = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                Operation = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                AuthorizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                MerchantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ProcessorReference = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ProcessorAmount = table.Column<long>(type: "bigint", nullable: true),
                ProcessorCurrency = table.Column<int>(type: "int", nullable: true),
                OurAmount = table.Column<long>(type: "bigint", nullable: true),
                OurCurrency = table.Column<int>(type: "int", nullable: true),
                ProcessorFee = table.Column<long>(type: "bigint", nullable: true),
                ExpectedFee = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReconciliationDiscrepancies", x => x.Id);
                table.ForeignKey(
                    name: "FK_ReconciliationDiscrepancies_ReconciliationRuns_RunId",
                    column: x => x.RunId,
                    principalTable: "ReconciliationRuns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ReconciliationDiscrepancies_MerchantId",
            table: "ReconciliationDiscrepancies",
            column: "MerchantId");

        migrationBuilder.CreateIndex(
            name: "IX_ReconciliationDiscrepancies_RunId",
            table: "ReconciliationDiscrepancies",
            column: "RunId");

        migrationBuilder.CreateIndex(
            name: "IX_ReconciliationRuns_Processor_Day",
            table: "ReconciliationRuns",
            columns: new[] { "Processor", "Day" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReconciliationDiscrepancies");

        migrationBuilder.DropTable(
            name: "ReconciliationRuns");
    }
}
