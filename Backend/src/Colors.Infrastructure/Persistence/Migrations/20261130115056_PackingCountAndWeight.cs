using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PackingCountAndWeight : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "WeighedWhenIssued",
                table: "Materials",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "IssuedCount",
                table: "MaterialIssueTicketLines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "IssuedWeight",
                table: "MaterialIssueTicketLines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedCount",
                table: "MaterialIssueTicketLines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedWeight",
                table: "MaterialIssueTicketLines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            // Packing issued before this went by its count, so each packing line's count is
            // its quantity (specification section 19.39).
            migrationBuilder.Sql(
                """
                UPDATE "MaterialIssueTicketLines" l
                SET "IssuedCount" = l."IssuedQuantity", "ReturnedCount" = l."ReturnedQuantity"
                FROM "Materials" m
                JOIN "MaterialCategories" c ON c."Id" = m."CategoryId"
                WHERE m."Id" = l."MaterialId" AND NOT c."IssuedOnTickets";
                """);

            // The bags now go out by weight, and the store moves by the required figure, so
            // they are kept in kilograms from here on. Every figure held for them in pieces —
            // the balance, the movements, the packs they arrive in, the minimum, the tickets —
            // is turned into kilograms by the weight of one bag, which Master Data already
            // has. A bag with no weight per piece is left as it is, for the administrator to
            // set in Master Data, rather than guessed.
            migrationBuilder.Sql(
                """
                CREATE TEMP TABLE bag_weights ON COMMIT DROP AS
                SELECT m."Id" AS id, m."UnitWeight" AS w
                FROM "Materials" m
                WHERE m."CountedAs" IN ('LargeBag', 'SmallBag')
                  AND m."UnitWeight" > 0
                  AND EXISTS (SELECT 1 FROM "Units" WHERE "Name" = 'Kilogram');

                UPDATE "MaterialInventory" i
                SET "CurrentQuantity" = ROUND(i."CurrentQuantity" * b.w, 3)
                FROM bag_weights b WHERE i."MaterialId" = b.id;

                UPDATE "MaterialInventoryMovements" mv
                SET "Quantity" = ROUND(mv."Quantity" * b.w, 3)
                FROM bag_weights b WHERE mv."MaterialId" = b.id;

                UPDATE "MaterialPackagings" p
                SET "QuantityInBaseUnit" = ROUND(p."QuantityInBaseUnit" * b.w, 3)
                FROM bag_weights b WHERE p."MaterialId" = b.id;

                UPDATE "MaterialIssueTicketLines" l
                SET "IssuedWeight" = ROUND(l."IssuedQuantity" * b.w, 3),
                    "ReturnedWeight" = ROUND(l."ReturnedQuantity" * b.w, 3),
                    "IssuedQuantity" = ROUND(l."IssuedQuantity" * b.w, 3),
                    "ReturnedQuantity" = ROUND(l."ReturnedQuantity" * b.w, 3)
                FROM bag_weights b WHERE l."MaterialId" = b.id;

                UPDATE "Materials" m
                SET "MinQuantity" = ROUND(m."MinQuantity" * b.w, 3),
                    "BaseUnitId" = (SELECT "Id" FROM "Units" WHERE "Name" = 'Kilogram'),
                    "UnitWeight" = NULL,
                    "WeighedWhenIssued" = TRUE
                FROM bag_weights b WHERE m."Id" = b.id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The bags' figures are not turned back into pieces: the columns go, and a
            // database that must go back restores the backup Migrate.ps1 takes first.
            migrationBuilder.DropColumn(
                name: "WeighedWhenIssued",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "IssuedCount",
                table: "MaterialIssueTicketLines");

            migrationBuilder.DropColumn(
                name: "IssuedWeight",
                table: "MaterialIssueTicketLines");

            migrationBuilder.DropColumn(
                name: "ReturnedCount",
                table: "MaterialIssueTicketLines");

            migrationBuilder.DropColumn(
                name: "ReturnedWeight",
                table: "MaterialIssueTicketLines");
        }
    }
}
