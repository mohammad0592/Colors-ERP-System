using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ShiftLineDone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DoneAt",
                table: "ShiftLines",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DoneByUserId",
                table: "ShiftLines",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_shift_lines_done_together",
                table: "ShiftLines",
                sql: "(\"DoneAt\" IS NULL) = (\"DoneByUserId\" IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_shift_lines_done_together",
                table: "ShiftLines");

            migrationBuilder.DropColumn(
                name: "DoneAt",
                table: "ShiftLines");

            migrationBuilder.DropColumn(
                name: "DoneByUserId",
                table: "ShiftLines");
        }
    }
}
