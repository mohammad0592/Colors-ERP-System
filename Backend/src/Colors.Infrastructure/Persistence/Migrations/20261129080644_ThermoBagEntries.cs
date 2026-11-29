using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ThermoBagEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CountClosedAt",
                table: "ThermoTestReports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CountClosedByUserId",
                table: "ThermoTestReports",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ThermoBagAdditions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ThermoTestReportId = table.Column<int>(type: "integer", nullable: false),
                    BagCount = table.Column<int>(type: "integer", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AddedByUserId = table.Column<int>(type: "integer", nullable: false),
                    AfterRunEnded = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ThermoBagAdditions", x => x.Id);
                    table.CheckConstraint("ck_thermo_bag_additions_count", "\"BagCount\" >= 0");
                    table.ForeignKey(
                        name: "FK_ThermoBagAdditions_ThermoTestReports_ThermoTestReportId",
                        column: x => x.ThermoTestReportId,
                        principalTable: "ThermoTestReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ThermoBagAdditions_Users_AddedByUserId",
                        column: x => x.AddedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ThermoTestReports_CountClosedByUserId",
                table: "ThermoTestReports",
                column: "CountClosedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ThermoBagAdditions_AddedByUserId",
                table: "ThermoBagAdditions",
                column: "AddedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ThermoBagAdditions_ThermoTestReportId",
                table: "ThermoBagAdditions",
                column: "ThermoTestReportId");

            migrationBuilder.AddForeignKey(
                name: "FK_ThermoTestReports_Users_CountClosedByUserId",
                table: "ThermoTestReports",
                column: "CountClosedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Every count made before this was made once, after its roll came out — so it
            // is whole, and closed by the man who made it, at the time he made it. Each is
            // given the one entry it was, so the screen shows how its total was reached.
            // A count corrected since shows its corrected total as that entry; the
            // correction's own record keeps what it replaced (section 19.27).
            migrationBuilder.Sql(
                """
                UPDATE "ThermoTestReports"
                SET "CountClosedAt" = "TestedAt", "CountClosedByUserId" = "TestedByUserId"
                WHERE "CountClosedAt" IS NULL;

                INSERT INTO "ThermoBagAdditions" ("ThermoTestReportId", "BagCount", "AddedAt", "AddedByUserId", "AfterRunEnded")
                SELECT "Id", "BagCount", "TestedAt", "TestedByUserId", TRUE
                FROM "ThermoTestReports" t
                WHERE NOT EXISTS (SELECT 1 FROM "ThermoBagAdditions" a WHERE a."ThermoTestReportId" = t."Id");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ThermoTestReports_Users_CountClosedByUserId",
                table: "ThermoTestReports");

            migrationBuilder.DropTable(
                name: "ThermoBagAdditions");

            migrationBuilder.DropIndex(
                name: "IX_ThermoTestReports_CountClosedByUserId",
                table: "ThermoTestReports");

            migrationBuilder.DropColumn(
                name: "CountClosedAt",
                table: "ThermoTestReports");

            migrationBuilder.DropColumn(
                name: "CountClosedByUserId",
                table: "ThermoTestReports");
        }
    }
}
