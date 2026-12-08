using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ThermoShiftCarryOver : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ShiftLineId",
                table: "ProducedBags",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ShiftLineId",
                table: "BagPalletAssignments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // What was there before carries no shift of its own: a bag takes its run's — the
            // shift the roll finished on, as the reports have always counted it — and a bag
            // on a pallet the pallet's. From now on each is the shift it really happened in
            // (section 19.51).
            migrationBuilder.Sql(
                """
                UPDATE "ProducedBags" b SET "ShiftLineId" = p."ShiftLineId"
                FROM "ThermoProductions" p WHERE p."Id" = b."ThermoProductionId";

                UPDATE "BagPalletAssignments" a SET "ShiftLineId" = w."ShiftLineId"
                FROM "WoodenPallets" w WHERE w."Id" = a."WoodenPalletId";
                """);

            migrationBuilder.CreateTable(
                name: "ThermoRunCarryOvers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ThermoProductionId = table.Column<int>(type: "integer", nullable: false),
                    FromShiftLineId = table.Column<int>(type: "integer", nullable: false),
                    ToShiftLineId = table.Column<int>(type: "integer", nullable: false),
                    CarriedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ThermoRunCarryOvers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ThermoRunCarryOvers_ShiftLines_FromShiftLineId",
                        column: x => x.FromShiftLineId,
                        principalTable: "ShiftLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ThermoRunCarryOvers_ShiftLines_ToShiftLineId",
                        column: x => x.ToShiftLineId,
                        principalTable: "ShiftLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ThermoRunCarryOvers_ThermoProductions_ThermoProductionId",
                        column: x => x.ThermoProductionId,
                        principalTable: "ThermoProductions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_produced_bags_shift_line",
                table: "ProducedBags",
                column: "ShiftLineId");

            migrationBuilder.CreateIndex(
                name: "ix_bag_pallet_assignments_shift_line",
                table: "BagPalletAssignments",
                column: "ShiftLineId");

            migrationBuilder.CreateIndex(
                name: "ix_thermo_run_carry_overs_from",
                table: "ThermoRunCarryOvers",
                column: "FromShiftLineId");

            migrationBuilder.CreateIndex(
                name: "ix_thermo_run_carry_overs_run",
                table: "ThermoRunCarryOvers",
                column: "ThermoProductionId");

            migrationBuilder.CreateIndex(
                name: "ix_thermo_run_carry_overs_to",
                table: "ThermoRunCarryOvers",
                column: "ToShiftLineId");

            migrationBuilder.AddForeignKey(
                name: "FK_BagPalletAssignments_ShiftLines_ShiftLineId",
                table: "BagPalletAssignments",
                column: "ShiftLineId",
                principalTable: "ShiftLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProducedBags_ShiftLines_ShiftLineId",
                table: "ProducedBags",
                column: "ShiftLineId",
                principalTable: "ShiftLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BagPalletAssignments_ShiftLines_ShiftLineId",
                table: "BagPalletAssignments");

            migrationBuilder.DropForeignKey(
                name: "FK_ProducedBags_ShiftLines_ShiftLineId",
                table: "ProducedBags");

            migrationBuilder.DropTable(
                name: "ThermoRunCarryOvers");

            migrationBuilder.DropIndex(
                name: "ix_produced_bags_shift_line",
                table: "ProducedBags");

            migrationBuilder.DropIndex(
                name: "ix_bag_pallet_assignments_shift_line",
                table: "BagPalletAssignments");

            migrationBuilder.DropColumn(
                name: "ShiftLineId",
                table: "ProducedBags");

            migrationBuilder.DropColumn(
                name: "ShiftLineId",
                table: "BagPalletAssignments");
        }
    }
}
