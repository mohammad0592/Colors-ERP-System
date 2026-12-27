using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CountRecycledContainers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_recycled_containers_one_source",
                table: "RecycledContainers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recycled_containers_remaining",
                table: "RecycledContainers");

            migrationBuilder.AddColumn<decimal>(
                name: "CountedWeight",
                table: "StocktakeScans",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ObjectType",
                table: "StocktakeChanges",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AddColumn<int>(
                name: "CountedAtStocktakeId",
                table: "RecycledContainers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "StocktakeChange",
                table: "RecycledContainers",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_RecycledContainers_CountedAtStocktakeId",
                table: "RecycledContainers",
                column: "CountedAtStocktakeId");

            migrationBuilder.AddCheckConstraint(
                name: "ck_recycled_containers_one_source",
                table: "RecycledContainers",
                sql: "num_nonnulls(\"ShiftLineId\", \"ReturnedFromTicketId\", \"CountedAtStocktakeId\") = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_recycled_containers_remaining",
                table: "RecycledContainers",
                sql: "\"RemainingWeight\" >= 0 AND \"RemainingWeight\" <= \"Weight\" + \"StocktakeChange\"");

            migrationBuilder.AddForeignKey(
                name: "FK_RecycledContainers_Stocktakes_CountedAtStocktakeId",
                table: "RecycledContainers",
                column: "CountedAtStocktakeId",
                principalTable: "Stocktakes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // White and black recycle that the factory had added by hand, with loose stock on
            // them, were left apart from the containers (section 19.72): that stock is in no
            // container and could never be issued. A stocktake now counts it (section 19.75), so
            // they are joined to their colour as everywhere else. The loose stock stays on them,
            // seen in Inventory as in no container, until the next stocktake is applied.
            migrationBuilder.Sql(
                """
                CREATE TEMP TABLE recycle_joined ON COMMIT DROP AS
                SELECT m."Id" AS pile, c."Id" AS colour
                FROM "Materials" m
                JOIN "Units" u ON u."Id" = m."BaseUnitId" AND u."Name" = 'Kilogram'
                JOIN "Colors" c ON (m."Code" = 'RECYCLE W' AND c."Code" = 'W') OR (m."Code" = 'RECYCLE' AND c."Code" = 'B')
                WHERE NOT m."IsRecycledOutput"
                  AND m."IsActive"
                  AND NOT EXISTS (SELECT 1 FROM "Materials" o WHERE o."RecycledColorId" = c."Id");

                UPDATE "Materials" m
                SET "IsRecycledOutput" = TRUE, "RecycledColorId" = j.colour
                FROM recycle_joined j WHERE m."Id" = j.pile;

                -- What is in the white and black containers leaves the material it was stocked as
                -- for its own, so both ledgers show it and still add up. Never more out than that
                -- material says it holds: the migration must not stop the system over a few
                -- kilograms.
                CREATE TEMP TABLE recycle_moves ON COMMIT DROP AS
                SELECT j.pile, r."MaterialId" AS source, SUM(r."RemainingWeight") AS weight
                FROM "RecycledContainers" r
                JOIN recycle_joined j ON j.colour = r."ColorId"
                GROUP BY j.pile, r."MaterialId"
                HAVING SUM(r."RemainingWeight") > 0;

                UPDATE "RecycledContainers" r
                SET "MaterialId" = j.pile
                FROM recycle_joined j WHERE r."ColorId" = j.colour;

                INSERT INTO "MaterialInventoryMovements"
                    ("MaterialId", "MovementTypeId", "Quantity", "UserId", "MovementDate", "Notes")
                SELECT x.material, t."Id", x.weight, u."Id", now(),
                       'White and black recycle joined to their containers (section 19.75). The containers are the same.'
                FROM (
                    SELECT v.source AS material, 'Adjustment Out' AS kind,
                           LEAST(SUM(v.weight), MAX(i."CurrentQuantity")) AS weight
                    FROM recycle_moves v JOIN "MaterialInventory" i ON i."MaterialId" = v.source
                    GROUP BY v.source
                    UNION ALL
                    SELECT v.pile, 'Adjustment In', SUM(v.weight) FROM recycle_moves v GROUP BY v.pile) x
                JOIN "MovementTypes" t ON t."Name" = x.kind
                CROSS JOIN (SELECT MIN("Id") AS "Id" FROM "Users") u
                WHERE u."Id" IS NOT NULL AND x.weight > 0;

                UPDATE "MaterialInventory" i
                SET "CurrentQuantity" = GREATEST(0, i."CurrentQuantity" - v.weight), "LastUpdated" = now()
                FROM (SELECT source, SUM(weight) AS weight FROM recycle_moves GROUP BY source) v
                WHERE i."MaterialId" = v.source;

                INSERT INTO "MaterialInventory" ("MaterialId", "CurrentQuantity", "LastUpdated")
                SELECT pile, SUM(weight), now() FROM recycle_moves GROUP BY pile
                ON CONFLICT ("MaterialId") DO UPDATE
                    SET "CurrentQuantity" = "MaterialInventory"."CurrentQuantity" + EXCLUDED."CurrentQuantity",
                        "LastUpdated" = now();

                -- Their colour's roll formulas name them, as a new version (section 19.72).
                DO $formulas$
                DECLARE
                    f RECORD;
                    fresh integer;
                BEGIN
                    FOR f IN
                        SELECT rf."Id", rf."RecipeFamilyId", rf."ColorId", j.pile, g."Id" AS general
                        FROM "RollFormulas" rf
                        JOIN recycle_joined j ON j.colour = rf."ColorId"
                        JOIN "Materials" g ON g."IsRecycledOutput" AND g."RecycledColorId" IS NULL
                        WHERE rf."IsCurrent"
                          AND EXISTS (SELECT 1 FROM "RollFormulaIngredients" i
                                      WHERE i."RollFormulaId" = rf."Id" AND i."MaterialId" = g."Id")
                          AND NOT EXISTS (SELECT 1 FROM "RollFormulaIngredients" i
                                          WHERE i."RollFormulaId" = rf."Id" AND i."MaterialId" = j.pile)
                    LOOP
                        UPDATE "RollFormulas" SET "IsCurrent" = FALSE WHERE "Id" = f."Id";

                        INSERT INTO "RollFormulas"
                            ("RecipeFamilyId", "ColorId", "VersionNumber", "IsCurrent", "CreatedByUserId", "CreatedAt", "Notes")
                        SELECT f."RecipeFamilyId", f."ColorId", MAX("VersionNumber") + 1, TRUE,
                               (SELECT MIN("Id") FROM "Users"), now(),
                               'Recycled material of its own colour (section 19.75). The shares are the same.'
                        FROM "RollFormulas"
                        WHERE "RecipeFamilyId" = f."RecipeFamilyId" AND "ColorId" = f."ColorId"
                        RETURNING "Id" INTO fresh;

                        INSERT INTO "RollFormulaIngredients"
                            ("RollFormulaId", "MaterialId", "Percentage", "AddedOnTop", "IsResin")
                        SELECT fresh, CASE WHEN "MaterialId" = f.general THEN f.pile ELSE "MaterialId" END,
                               "Percentage", "AddedOnTop", "IsResin"
                        FROM "RollFormulaIngredients"
                        WHERE "RollFormulaId" = f."Id";
                    END LOOP;
                END
                $formulas$;

                DROP TABLE recycle_moves;
                DROP TABLE recycle_joined;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RecycledContainers_Stocktakes_CountedAtStocktakeId",
                table: "RecycledContainers");

            migrationBuilder.DropIndex(
                name: "IX_RecycledContainers_CountedAtStocktakeId",
                table: "RecycledContainers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recycled_containers_one_source",
                table: "RecycledContainers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_recycled_containers_remaining",
                table: "RecycledContainers");

            migrationBuilder.DropColumn(
                name: "CountedWeight",
                table: "StocktakeScans");

            migrationBuilder.DropColumn(
                name: "CountedAtStocktakeId",
                table: "RecycledContainers");

            migrationBuilder.DropColumn(
                name: "StocktakeChange",
                table: "RecycledContainers");

            migrationBuilder.AlterColumn<string>(
                name: "ObjectType",
                table: "StocktakeChanges",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_recycled_containers_one_source",
                table: "RecycledContainers",
                sql: "(\"ShiftLineId\" IS NULL) <> (\"ReturnedFromTicketId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_recycled_containers_remaining",
                table: "RecycledContainers",
                sql: "\"RemainingWeight\" >= 0 AND \"RemainingWeight\" <= \"Weight\"");
        }
    }
}
