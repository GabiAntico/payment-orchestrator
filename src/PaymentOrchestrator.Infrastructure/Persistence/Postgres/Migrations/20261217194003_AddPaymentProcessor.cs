using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261217194003_AddPaymentProcessor : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Processor",
            table: "Payments",
            type: "character varying(20)",
            unicode: false,
            maxLength: 20,
            nullable: true);

        // Every payment so far went to the only processor there was, the simulator now named "alpha" (D-023).
        migrationBuilder.Sql("UPDATE \"Payments\" SET \"Processor\" = 'alpha'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Processor",
            table: "Payments");
    }
}
