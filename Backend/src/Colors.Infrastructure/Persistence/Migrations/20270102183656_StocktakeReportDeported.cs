using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StocktakeReportDeported : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_deported_reports_shift_or_month",
                table: "DeportedReports");

            migrationBuilder.AddColumn<int>(
                name: "StocktakeId",
                table: "DeportedReports",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeportedReports_StocktakeId",
                table: "DeportedReports",
                column: "StocktakeId");

            migrationBuilder.CreateIndex(
                name: "ux_deported_reports_stocktake",
                table: "DeportedReports",
                columns: new[] { "Report", "StocktakeId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_deported_reports_names_one_thing",
                table: "DeportedReports",
                sql: "(\"Report\" = 'Monthly') = (\"Month\" IS NOT NULL) AND (\"Report\" = 'Stocktake') = (\"StocktakeId\" IS NOT NULL) AND (\"Report\" NOT IN ('Monthly', 'Stocktake')) = (\"ShiftReportId\" IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_DeportedReports_Stocktakes_StocktakeId",
                table: "DeportedReports",
                column: "StocktakeId",
                principalTable: "Stocktakes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DeportedReports_Stocktakes_StocktakeId",
                table: "DeportedReports");

            migrationBuilder.DropIndex(
                name: "IX_DeportedReports_StocktakeId",
                table: "DeportedReports");

            migrationBuilder.DropIndex(
                name: "ux_deported_reports_stocktake",
                table: "DeportedReports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_deported_reports_names_one_thing",
                table: "DeportedReports");

            migrationBuilder.DropColumn(
                name: "StocktakeId",
                table: "DeportedReports");

            migrationBuilder.AddCheckConstraint(
                name: "ck_deported_reports_shift_or_month",
                table: "DeportedReports",
                sql: "(\"Report\" = 'Monthly') = (\"Month\" IS NOT NULL) AND (\"ShiftReportId\" IS NULL) = (\"Month\" IS NOT NULL)");
        }
    }
}
