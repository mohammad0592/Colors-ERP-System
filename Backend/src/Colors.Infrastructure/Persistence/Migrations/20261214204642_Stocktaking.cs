using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stocktaking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WrittenOffAt",
                table: "WoodenPallets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WrittenOffByUserId",
                table: "WoodenPallets",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WrittenOffReason",
                table: "WoodenPallets",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Stocktakes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    OpenedByUserId = table.Column<int>(type: "integer", nullable: false),
                    OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AppliedByUserId = table.Column<int>(type: "integer", nullable: true),
                    AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledByUserId = table.Column<int>(type: "integer", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Stocktakes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StocktakeChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StocktakeId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ObjectType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ObjectId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Was = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Now = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StocktakeChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StocktakeChanges_Stocktakes_StocktakeId",
                        column: x => x.StocktakeId,
                        principalTable: "Stocktakes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StocktakeScans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StocktakeId = table.Column<int>(type: "integer", nullable: false),
                    Value = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    ObjectType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ObjectId = table.Column<int>(type: "integer", nullable: true),
                    IsRecount = table.Column<bool>(type: "boolean", nullable: false),
                    RecountOfPalletId = table.Column<int>(type: "integer", nullable: true),
                    ScannedByUserId = table.Column<int>(type: "integer", nullable: false),
                    ScannedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StocktakeScans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StocktakeScans_Stocktakes_StocktakeId",
                        column: x => x.StocktakeId,
                        principalTable: "Stocktakes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_pallets_written_off_together",
                table: "WoodenPallets",
                sql: "(\"WrittenOffAt\" IS NULL) = (\"WrittenOffByUserId\" IS NULL) AND (\"WrittenOffAt\" IS NULL) = (\"WrittenOffReason\" IS NULL) AND (\"WrittenOffAt\" IS NULL OR \"ShippedAt\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_StocktakeChanges_StocktakeId",
                table: "StocktakeChanges",
                column: "StocktakeId");

            migrationBuilder.CreateIndex(
                name: "ux_stocktake_scans_value",
                table: "StocktakeScans",
                columns: new[] { "StocktakeId", "Value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_stocktakes_number",
                table: "Stocktakes",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_stocktakes_one_counting",
                table: "Stocktakes",
                column: "Status",
                unique: true,
                filter: "\"Status\" = 'Counting'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StocktakeChanges");

            migrationBuilder.DropTable(
                name: "StocktakeScans");

            migrationBuilder.DropTable(
                name: "Stocktakes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pallets_written_off_together",
                table: "WoodenPallets");

            migrationBuilder.DropColumn(
                name: "WrittenOffAt",
                table: "WoodenPallets");

            migrationBuilder.DropColumn(
                name: "WrittenOffByUserId",
                table: "WoodenPallets");

            migrationBuilder.DropColumn(
                name: "WrittenOffReason",
                table: "WoodenPallets");
        }
    }
}
