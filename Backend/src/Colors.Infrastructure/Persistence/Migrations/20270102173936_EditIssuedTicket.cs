using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EditIssuedTicket : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EditedAt",
                table: "MaterialIssueTickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EditedByUserId",
                table: "MaterialIssueTickets",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MaterialIssueTickets_EditedByUserId",
                table: "MaterialIssueTickets",
                column: "EditedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_MaterialIssueTickets_Users_EditedByUserId",
                table: "MaterialIssueTickets",
                column: "EditedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssueTickets_Users_EditedByUserId",
                table: "MaterialIssueTickets");

            migrationBuilder.DropIndex(
                name: "IX_MaterialIssueTickets_EditedByUserId",
                table: "MaterialIssueTickets");

            migrationBuilder.DropColumn(
                name: "EditedAt",
                table: "MaterialIssueTickets");

            migrationBuilder.DropColumn(
                name: "EditedByUserId",
                table: "MaterialIssueTickets");
        }
    }
}
