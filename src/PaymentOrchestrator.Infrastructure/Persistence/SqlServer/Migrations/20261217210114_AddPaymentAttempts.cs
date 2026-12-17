using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261217210114_AddPaymentAttempts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ProcessorReference",
            table: "Payments",
            type: "uniqueidentifier",
            nullable: true);

        // Payments so far were sent to their processor with their own id as the idempotency key (D-025).
        migrationBuilder.Sql("UPDATE [Payments] SET [ProcessorReference] = [Id] WHERE [Processor] IS NOT NULL");

        migrationBuilder.CreateTable(
            name: "PaymentAttempts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Number = table.Column<int>(type: "int", nullable: false),
                Processor = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                Outcome = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                Reason = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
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
