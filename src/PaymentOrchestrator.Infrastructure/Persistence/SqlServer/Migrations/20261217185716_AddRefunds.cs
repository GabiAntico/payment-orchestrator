using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261217185716_AddRefunds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "RefundId",
            table: "IdempotencyKeys",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PaymentRefunds",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Amount = table.Column<long>(type: "bigint", nullable: false),
                Currency = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PaymentRefunds", x => x.Id);
                table.ForeignKey(
                    name: "FK_PaymentRefunds_Payments_PaymentId",
                    column: x => x.PaymentId,
                    principalTable: "Payments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_IdempotencyKeys_RefundId",
            table: "IdempotencyKeys",
            column: "RefundId");

        migrationBuilder.CreateIndex(
            name: "IX_PaymentRefunds_PaymentId",
            table: "PaymentRefunds",
            column: "PaymentId");

        migrationBuilder.AddForeignKey(
            name: "FK_IdempotencyKeys_PaymentRefunds_RefundId",
            table: "IdempotencyKeys",
            column: "RefundId",
            principalTable: "PaymentRefunds",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_IdempotencyKeys_PaymentRefunds_RefundId",
            table: "IdempotencyKeys");

        migrationBuilder.DropTable(
            name: "PaymentRefunds");

        migrationBuilder.DropIndex(
            name: "IX_IdempotencyKeys_RefundId",
            table: "IdempotencyKeys");

        migrationBuilder.DropColumn(
            name: "RefundId",
            table: "IdempotencyKeys");
    }
}
