using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261225075416_AddProcessorPaymentId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ProcessorPaymentId",
            table: "PaymentAttempts",
            type: "character varying(64)",
            unicode: false,
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ProcessorPaymentId",
            table: "PaymentAttempts");
    }
}
