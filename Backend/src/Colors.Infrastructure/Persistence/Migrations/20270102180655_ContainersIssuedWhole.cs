using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContainersIssuedWhole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LeftoverContainerId",
                table: "RecycledContainerDraws",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedWeight",
                table: "RecycledContainerDraws",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_recycled_container_draws_leftover",
                table: "RecycledContainerDraws",
                column: "LeftoverContainerId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_recycled_container_draws_returned",
                table: "RecycledContainerDraws",
                sql: "\"ReturnedWeight\" IS NULL OR (\"ReturnedWeight\" >= 0 AND \"ReturnedWeight\" <= \"Weight\")");

            migrationBuilder.AddForeignKey(
                name: "FK_RecycledContainerDraws_RecycledContainers_LeftoverContainer~",
                table: "RecycledContainerDraws",
                column: "LeftoverContainerId",
                principalTable: "RecycledContainers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RecycledContainerDraws_RecycledContainers_LeftoverContainer~",
                table: "RecycledContainerDraws");

            migrationBuilder.DropIndex(
                name: "ux_recycled_container_draws_leftover",
                table: "RecycledContainerDraws");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recycled_container_draws_returned",
                table: "RecycledContainerDraws");

            migrationBuilder.DropColumn(
                name: "LeftoverContainerId",
                table: "RecycledContainerDraws");

            migrationBuilder.DropColumn(
                name: "ReturnedWeight",
                table: "RecycledContainerDraws");
        }
    }
}
