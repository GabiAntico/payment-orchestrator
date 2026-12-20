using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261219151331_AddDemoDiscrepancies : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Fault",
            table: "SimulatorOperations",
            type: "varchar(20)",
            unicode: false,
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OurStatus",
            table: "ReconciliationDiscrepancies",
            type: "varchar(20)",
            unicode: false,
            maxLength: 20,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Fault",
            table: "SimulatorOperations");

        migrationBuilder.DropColumn(
            name: "OurStatus",
            table: "ReconciliationDiscrepancies");
    }
}
