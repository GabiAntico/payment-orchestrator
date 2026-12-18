using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261217235951_AddPaymentEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "LastEventNumber",
            table: "Payments",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "PaymentEvents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MerchantId = table.Column<Guid>(type: "uuid", nullable: false),
                PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                Type = table.Column<string>(type: "character varying(40)", unicode: false, maxLength: 40, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", unicode: false, maxLength: 20, nullable: false),
                StatusReason = table.Column<string>(type: "character varying(100)", unicode: false, maxLength: 100, nullable: true),
                Processor = table.Column<string>(type: "character varying(20)", unicode: false, maxLength: 20, nullable: true),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Amount = table.Column<long>(type: "bigint", nullable: false),
                Currency = table.Column<int>(type: "integer", nullable: false),
                RefundedAmount = table.Column<long>(type: "bigint", nullable: false),
                RefundedCurrency = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PaymentEvents", x => x.Id);
                table.ForeignKey(
                    name: "FK_PaymentEvents_Payments_PaymentId",
                    column: x => x.PaymentId,
                    principalTable: "Payments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PaymentEvents_PaymentId_Number",
            table: "PaymentEvents",
            columns: new[] { "PaymentId", "Number" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PaymentEvents");

        migrationBuilder.DropColumn(
            name: "LastEventNumber",
            table: "Payments");
    }
}
