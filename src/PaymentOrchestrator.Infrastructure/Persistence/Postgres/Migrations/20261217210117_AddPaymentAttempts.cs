using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261217210117_AddPaymentAttempts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ProcessorReference",
            table: "Payments",
            type: "uuid",
            nullable: true);

        // Payments so far were sent to their processor with their own id as the idempotency key (D-025).
        migrationBuilder.Sql("UPDATE \"Payments\" SET \"ProcessorReference\" = \"Id\" WHERE \"Processor\" IS NOT NULL");

        migrationBuilder.CreateTable(
            name: "PaymentAttempts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                Processor = table.Column<string>(type: "character varying(20)", unicode: false, maxLength: 20, nullable: false),
                Outcome = table.Column<string>(type: "character varying(20)", unicode: false, maxLength: 20, nullable: true),
                Reason = table.Column<string>(type: "character varying(100)", unicode: false, maxLength: 100, nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PaymentId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PaymentAttempts", x => x.Id);
                table.ForeignKey(
                    name: "FK_PaymentAttempts_Payments_PaymentId",
                    column: x => x.PaymentId,
                    principalTable: "Payments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Payments_ProcessorReference",
            table: "Payments",
            column: "ProcessorReference");

        migrationBuilder.CreateIndex(
            name: "IX_PaymentAttempts_PaymentId_Number",
            table: "PaymentAttempts",
            columns: new[] { "PaymentId", "Number" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PaymentAttempts");

        migrationBuilder.DropIndex(
            name: "IX_Payments_ProcessorReference",
            table: "Payments");

        migrationBuilder.DropColumn(
            name: "ProcessorReference",
            table: "Payments");
    }
}
