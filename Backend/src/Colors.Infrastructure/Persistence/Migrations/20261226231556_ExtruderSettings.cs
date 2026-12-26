using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExtruderSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ExtruderAverageHeat",
                table: "ShiftLines",
                type: "numeric(9,2)",
                precision: 9,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExtruderPressure",
                table: "ShiftLines",
                type: "numeric(9,2)",
                precision: 9,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExtruderSpeed",
                table: "ShiftLines",
                type: "numeric(9,2)",
                precision: 9,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExtruderTensionSpeed",
                table: "ShiftLines",
                type: "numeric(9,2)",
                precision: 9,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExtruderAverageHeat",
                table: "ShiftLines");

            migrationBuilder.DropColumn(
                name: "ExtruderPressure",
                table: "ShiftLines");

            migrationBuilder.DropColumn(
                name: "ExtruderSpeed",
                table: "ShiftLines");

            migrationBuilder.DropColumn(
                name: "ExtruderTensionSpeed",
                table: "ShiftLines");
        }
    }
}
