using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IssueTicketDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPacking",
                table: "MaterialIssueTickets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // A ticket's kind was read off its lines; a draft has none yet, so it is kept
            // (section 19.53). Every ticket so far is packing when nothing on it is raw.
            migrationBuilder.Sql(
                """
                UPDATE "MaterialIssueTickets" t SET "IsPacking" = NOT EXISTS (
                    SELECT 1 FROM "MaterialIssueTicketLines" l
                    JOIN "Materials" m ON m."Id" = l."MaterialId"
                    JOIN "MaterialCategories" c ON c."Id" = m."CategoryId"
                    WHERE l."TicketId" = t."Id" AND c."IssuedOnTickets");
                """);

            migrationBuilder.CreateTable(
                name: "MaterialIssueDraftLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TicketId = table.Column<int>(type: "integer", nullable: false),
                    MaterialId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    Count = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    Weight = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    Containers = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialIssueDraftLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaterialIssueDraftLines_MaterialIssueTickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "MaterialIssueTickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MaterialIssueDraftLines_Materials_MaterialId",
                        column: x => x.MaterialId,
                        principalTable: "Materials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MaterialIssueDraftLines_MaterialId",
                table: "MaterialIssueDraftLines",
                column: "MaterialId");

            migrationBuilder.CreateIndex(
                name: "ux_issue_draft_lines_ticket_material",
                table: "MaterialIssueDraftLines",
                columns: new[] { "TicketId", "MaterialId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MaterialIssueDraftLines");

            migrationBuilder.DropColumn(
                name: "IsPacking",
                table: "MaterialIssueTickets");
        }
    }
}
