using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecycledContainers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ContainerNumberCounters",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    NextNumber = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContainerNumberCounters", x => x.Day);
                    table.CheckConstraint("ck_container_number_positive", "\"NextNumber\" > 0");
                });

            migrationBuilder.CreateTable(
                name: "RecycledContainers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ShiftLineId = table.Column<int>(type: "integer", nullable: true),
                    ReturnedFromTicketId = table.Column<int>(type: "integer", nullable: true),
                    ColorId = table.Column<int>(type: "integer", nullable: true),
                    Weight = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    RemainingWeight = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    RecordedByUserId = table.Column<int>(type: "integer", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EditedByUserId = table.Column<int>(type: "integer", nullable: true),
                    EditedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecycledContainers", x => x.Id);
                    table.CheckConstraint("ck_recycled_containers_one_source", "(\"ShiftLineId\" IS NULL) <> (\"ReturnedFromTicketId\" IS NULL)");
                    table.CheckConstraint("ck_recycled_containers_remaining", "\"RemainingWeight\" >= 0 AND \"RemainingWeight\" <= \"Weight\"");
                    table.CheckConstraint("ck_recycled_containers_weight_positive", "\"Weight\" > 0");
                    table.ForeignKey(
                        name: "FK_RecycledContainers_Colors_ColorId",
                        column: x => x.ColorId,
                        principalTable: "Colors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecycledContainers_MaterialIssueTickets_ReturnedFromTicketId",
                        column: x => x.ReturnedFromTicketId,
                        principalTable: "MaterialIssueTickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecycledContainers_ShiftLines_ShiftLineId",
                        column: x => x.ShiftLineId,
                        principalTable: "ShiftLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecycledContainers_Users_EditedByUserId",
                        column: x => x.EditedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecycledContainers_Users_RecordedByUserId",
                        column: x => x.RecordedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // What the recycler recorded before containers (section 11): one figure a line of
            // a shift. Kept, so those shifts still say what they produced — no colour, no
            // code, and nothing left in them: the loose stock is set to zero below.
            migrationBuilder.Sql(
                """
                INSERT INTO "RecycledContainers"
                    ("ShiftLineId", "Weight", "RemainingWeight", "RecordedByUserId", "RecordedAt", "Notes")
                SELECT "ShiftLineId", "RecycledMaterialWeight", 0, "RecordedByUserId", "RecordedAt", "Notes"
                FROM "RecyclerProductions"
                ORDER BY "Id";
                """);

            migrationBuilder.DropTable(
                name: "RecyclerProductions");

            // Recycled material now lives in labelled containers, and the store's figure is
            // what they hold together (section 19.48). The loose stock from before is in no
            // container, and the factory has none to keep: it goes out as an adjustment the
            // ledger can show, so the figure is zero and still adds up.
            migrationBuilder.Sql(
                """
                INSERT INTO "MaterialInventoryMovements"
                    ("MaterialId", "MovementTypeId", "Quantity", "UserId", "MovementDate", "Notes")
                SELECT i."MaterialId", t."Id", i."CurrentQuantity", u."Id", now(),
                       'Recycled material now lives in labelled containers (section 19.48). The loose stock from before was in none, and was set to zero.'
                FROM "MaterialInventory" i
                JOIN "Materials" m ON m."Id" = i."MaterialId" AND m."IsRecycledOutput"
                JOIN "MovementTypes" t ON t."Name" = 'Adjustment Out'
                CROSS JOIN (SELECT MIN("Id") AS "Id" FROM "Users") u
                WHERE i."CurrentQuantity" > 0 AND u."Id" IS NOT NULL;

                UPDATE "MaterialInventory" i
                SET "CurrentQuantity" = 0, "LastUpdated" = now()
                FROM "Materials" m
                WHERE m."Id" = i."MaterialId" AND m."IsRecycledOutput" AND i."CurrentQuantity" > 0;
                """);

            migrationBuilder.CreateTable(
                name: "RecycledContainerDraws",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TicketLineId = table.Column<int>(type: "integer", nullable: false),
                    ContainerId = table.Column<int>(type: "integer", nullable: false),
                    Weight = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecycledContainerDraws", x => x.Id);
                    table.CheckConstraint("ck_recycled_container_draws_weight_positive", "\"Weight\" > 0");
                    table.ForeignKey(
                        name: "FK_RecycledContainerDraws_MaterialIssueTicketLines_TicketLineId",
                        column: x => x.TicketLineId,
                        principalTable: "MaterialIssueTicketLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecycledContainerDraws_RecycledContainers_ContainerId",
                        column: x => x.ContainerId,
                        principalTable: "RecycledContainers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_recycled_container_draws_container",
                table: "RecycledContainerDraws",
                column: "ContainerId");

            migrationBuilder.CreateIndex(
                name: "ux_recycled_container_draws_line_container",
                table: "RecycledContainerDraws",
                columns: new[] { "TicketLineId", "ContainerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecycledContainers_EditedByUserId",
                table: "RecycledContainers",
                column: "EditedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RecycledContainers_RecordedByUserId",
                table: "RecycledContainers",
                column: "RecordedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RecycledContainers_ReturnedFromTicketId",
                table: "RecycledContainers",
                column: "ReturnedFromTicketId");

            migrationBuilder.CreateIndex(
                name: "ix_recycled_containers_in_store",
                table: "RecycledContainers",
                column: "ColorId",
                filter: "\"RemainingWeight\" > 0");

            migrationBuilder.CreateIndex(
                name: "ix_recycled_containers_paged",
                table: "RecycledContainers",
                columns: new[] { "RecordedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "ix_recycled_containers_shift_line",
                table: "RecycledContainers",
                column: "ShiftLineId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContainerNumberCounters");

            migrationBuilder.DropTable(
                name: "RecycledContainerDraws");

            migrationBuilder.DropTable(
                name: "RecycledContainers");

            migrationBuilder.CreateTable(
                name: "RecyclerProductions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ShiftLineId = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedByUserId = table.Column<int>(type: "integer", nullable: false),
                    RecycledMaterialWeight = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecyclerProductions", x => x.Id);
                    table.CheckConstraint("ck_recycler_weight_positive", "\"RecycledMaterialWeight\" > 0");
                    table.ForeignKey(
                        name: "FK_RecyclerProductions_ShiftLines_ShiftLineId",
                        column: x => x.ShiftLineId,
                        principalTable: "ShiftLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecyclerProductions_Users_RecordedByUserId",
                        column: x => x.RecordedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RecyclerProductions_RecordedByUserId",
                table: "RecyclerProductions",
                column: "RecordedByUserId");

            migrationBuilder.CreateIndex(
                name: "ix_recycler_productions_paged",
                table: "RecyclerProductions",
                columns: new[] { "RecordedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "ux_recycler_shift_line",
                table: "RecyclerProductions",
                column: "ShiftLineId",
                unique: true);
        }
    }
}
