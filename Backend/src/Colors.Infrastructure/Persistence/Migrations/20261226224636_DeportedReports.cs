using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeportedReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DeportedReports",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Report = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ShiftReportId = table.Column<int>(type: "integer", nullable: true),
                    Month = table.Column<DateOnly>(type: "date", nullable: true),
                    IsDeported = table.Column<bool>(type: "boolean", nullable: false),
                    ChangedByUserId = table.Column<int>(type: "integer", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeportedReports", x => x.Id);
                    table.CheckConstraint("ck_deported_reports_shift_or_month", "(\"Report\" = 'Monthly') = (\"Month\" IS NOT NULL) AND (\"ShiftReportId\" IS NULL) = (\"Month\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_DeportedReports_ShiftReports_ShiftReportId",
                        column: x => x.ShiftReportId,
                        principalTable: "ShiftReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DeportedReports_Users_ChangedByUserId",
                        column: x => x.ChangedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeportedReports_ChangedByUserId",
                table: "DeportedReports",
                column: "ChangedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DeportedReports_ShiftReportId",
                table: "DeportedReports",
                column: "ShiftReportId");

            migrationBuilder.CreateIndex(
                name: "ux_deported_reports_month",
                table: "DeportedReports",
                columns: new[] { "Report", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_deported_reports_shift",
                table: "DeportedReports",
                columns: new[] { "Report", "ShiftReportId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeportedReports");
        }
    }
}
