using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentOrchestrator.Infrastructure.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261219125439_AddSimulatorOperations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SimulatorOperations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Processor = table.Column<string>(type: "character varying(20)", unicode: false, maxLength: 20, nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", unicode: false, maxLength: 20, nullable: false),
                AuthorizationId = table.Column<Guid>(type: "uuid", nullable: false),
                Key = table.Column<string>(type: "character varying(255)", unicode: false, maxLength: 255, nullable: false),
                Amount = table.Column<long>(type: "bigint", nullable: false),
                Currency = table.Column<int>(type: "integer", nullable: false),
                Approved = table.Column<bool>(type: "boolean", nullable: false),
                Reason = table.Column<string>(type: "character varying(100)", unicode: false, maxLength: 100, nullable: true),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SimulatorOperations", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SimulatorOperations_Processor_AuthorizationId_Kind_Key",
            table: "SimulatorOperations",
            columns: new[] { "Processor", "AuthorizationId", "Kind", "Key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SimulatorOperations_Processor_OccurredAt",
            table: "SimulatorOperations",
            columns: new[] { "Processor", "OccurredAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SimulatorOperations");
    }
}
