using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChooseWhatToCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Before there was a choice a stocktake counted everything, and one being counted
            // while the system is updated goes on doing so.
            migrationBuilder.AddColumn<bool>(
                name: "CountsBagsAndPallets",
                table: "Stocktakes",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CountsRecycle",
                table: "Stocktakes",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CountsRolls",
                table: "Stocktakes",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            // A closed one that neither scanned nor changed any recycle is from before containers
            // were counted (section 19.75), and must not be shown as having counted them.
            migrationBuilder.Sql(
                """
                UPDATE "Stocktakes" s
                SET "CountsRecycle" = FALSE
                WHERE s."Status" <> 'Counting'
                  AND NOT EXISTS (SELECT 1 FROM "StocktakeScans" x
                                  WHERE x."StocktakeId" = s."Id" AND x."ObjectType" = 'Container')
                  AND NOT EXISTS (SELECT 1 FROM "StocktakeChanges" c
                                  WHERE c."StocktakeId" = s."Id"
                                    AND (c."ObjectType" = 'Container' OR c."ObjectType" IS NULL));
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_stocktakes_counts_something",
                table: "Stocktakes",
                sql: "\"CountsRolls\" OR \"CountsBagsAndPallets\" OR \"CountsRecycle\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stocktakes_counts_something",
                table: "Stocktakes");

            migrationBuilder.DropColumn(
                name: "CountsBagsAndPallets",
                table: "Stocktakes");

            migrationBuilder.DropColumn(
                name: "CountsRecycle",
                table: "Stocktakes");

            migrationBuilder.DropColumn(
                name: "CountsRolls",
                table: "Stocktakes");
        }
    }
}
