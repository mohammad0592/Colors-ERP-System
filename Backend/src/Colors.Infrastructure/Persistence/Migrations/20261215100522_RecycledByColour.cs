using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecycledByColour : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_materials_recycled_output",
                table: "Materials");

            migrationBuilder.AddColumn<int>(
                name: "MaterialId",
                table: "RecycledContainers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecycledColorId",
                table: "Materials",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecycledContainers_MaterialId",
                table: "RecycledContainers",
                column: "MaterialId");

            migrationBuilder.CreateIndex(
                name: "ux_materials_recycled_colour",
                table: "Materials",
                column: "RecycledColorId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_materials_recycled_output",
                table: "Materials",
                column: "IsRecycledOutput",
                unique: true,
                filter: "\"IsRecycledOutput\" AND \"RecycledColorId\" IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_materials_recycled_colour",
                table: "Materials",
                sql: "\"RecycledColorId\" IS NULL OR \"IsRecycledOutput\"");

            migrationBuilder.AddForeignKey(
                name: "FK_Materials_Colors_RecycledColorId",
                table: "Materials",
                column: "RecycledColorId",
                principalTable: "Colors",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RecycledContainers_Materials_MaterialId",
                table: "RecycledContainers",
                column: "MaterialId",
                principalTable: "Materials",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // The factory's raw-material list as it stands now (section 19.72). A database
            // seeded today has no materials when this runs, and the seeder writes the list
            // itself; here it is for one already in use. A code already there is kept as it is.
            foreach (var (code, name, arabic) in new[]
            {
                ("GPPS0002", "GPPS Granules – Normal", "حبيبات بولسترين عادي"),
                ("RECYCLE W", "Recycled Granules – White", "مواد محببة لون ابيض"),
                ("RECYCLE", "Recycled Granules – Black", "مواد محببة لون أسود"),
                ("REWORK", "Plastic Trimmings (Rework)", "زوائد البلاستيكية"),
                ("ADIP2696", "Anti-Breakage Agent (Foam)", "مادة تمنع تكسر الفلين"),
                ("ADC007", "Red Colourant MS402319RED XPS MB (Tosaf)", "صبغه لون احمر توساف MS402319RED XPS MB"),
            })
            {
                migrationBuilder.Sql(
                    $"""
                    INSERT INTO "Materials"
                        ("Code", "Name", "ArabicName", "CategoryId", "BaseUnitId", "MinQuantity", "CountedAs",
                         "IsRecycledOutput", "WeighedWhenIssued", "BarcodeTracked", "IsActive")
                    SELECT '{code}', '{name}', '{arabic}', c."Id", u."Id", 0, 'None', FALSE, FALSE, FALSE, TRUE
                    FROM (SELECT "Id" FROM "MaterialCategories" WHERE "IssuedOnTickets" ORDER BY "Id" LIMIT 1) c,
                         (SELECT "Id" FROM "Units" WHERE "Name" = 'Kilogram' LIMIT 1) u
                    WHERE EXISTS (SELECT 1 FROM "Materials")
                      AND NOT EXISTS (SELECT 1 FROM "Materials" WHERE "Code" = '{code}');
                    """);
            }

            migrationBuilder.Sql(
                """
                -- Two names worded as on the new list, where nobody has reworded them since.
                UPDATE "Materials" SET "ArabicName" = 'صبغه لون ازرق توساف MS65794EU'
                WHERE "Code" = 'ADC006' AND "ArabicName" = 'صبغه لون ازرق MS65794EU توساف';
                UPDATE "Materials" SET "ArabicName" = 'ماده مضادة + امتصاص ST9237PS ANTISTATIC'
                WHERE "Code" = 'ADAN002' AND "ArabicName" = 'ST9237PS ANTISTATIC ماده مضادة + امتصاص';

                -- Everything on the list is in use.
                UPDATE "Materials" SET "IsActive" = TRUE
                WHERE NOT "IsActive" AND "Code" IN
                    ('REWORK', 'RECYCLE W', 'RECYCLE', 'GPPS0002', 'GPPS0001', 'BUTAN', 'ADTALC', 'ADNU1811',
                     'ADMK901', 'ADIP2696', 'ADC007', 'ADC006', 'ADC005', 'ADC004', 'ADC003', 'ADC002', 'ADC001',
                     'ADAN002', 'ADAN001');

                -- White and black recycle become what the recycler's white and black containers
                -- are stocked as. Not one added by hand that already holds loose stock: that
                -- weight is in no container, and nothing could ever be issued from it. Those
                -- colours then stay in the general material until somebody sorts the stock out.
                UPDATE "Materials" m
                SET "IsRecycledOutput" = TRUE, "RecycledColorId" = c."Id"
                FROM "Colors" c
                WHERE ((m."Code" = 'RECYCLE W' AND c."Code" = 'W') OR (m."Code" = 'RECYCLE' AND c."Code" = 'B'))
                  AND NOT EXISTS (SELECT 1 FROM "MaterialInventory" i
                                  WHERE i."MaterialId" = m."Id" AND i."CurrentQuantity" <> 0);

                -- Every container is told its material. Those from before containers have no
                -- colour and nothing in them, and stay without one.
                UPDATE "RecycledContainers" r
                SET "MaterialId" = (
                    SELECT m."Id" FROM "Materials" m
                    WHERE m."IsRecycledOutput" AND (m."RecycledColorId" = r."ColorId" OR m."RecycledColorId" IS NULL)
                    ORDER BY (m."RecycledColorId" IS NULL) LIMIT 1)
                WHERE r."ColorId" IS NOT NULL;

                -- What is still in the white and black ones moves to its own material, out of
                -- the general one and in again, so both ledgers show it and still add up. Never
                -- more out than the general one says it holds: had the two drifted apart, the
                -- migration would stop here, and the system with it, over a few kilograms.
                CREATE TEMP TABLE recycled_moves ON COMMIT DROP AS
                SELECT r."MaterialId" AS pile, g."Id" AS general, SUM(r."RemainingWeight") AS weight
                FROM "RecycledContainers" r
                JOIN "Materials" p ON p."Id" = r."MaterialId" AND p."RecycledColorId" IS NOT NULL
                JOIN "Materials" g ON g."IsRecycledOutput" AND g."RecycledColorId" IS NULL
                GROUP BY r."MaterialId", g."Id"
                HAVING SUM(r."RemainingWeight") > 0;

                INSERT INTO "MaterialInventoryMovements"
                    ("MaterialId", "MovementTypeId", "Quantity", "UserId", "MovementDate", "Notes")
                SELECT x.material, t."Id", x.weight, u."Id", now(),
                       'White and black recycled material each became a material of their own (section 19.72). The containers are the same.'
                FROM (
                    SELECT v.general AS material, 'Adjustment Out' AS kind,
                           LEAST(SUM(v.weight), MAX(i."CurrentQuantity")) AS weight
                    FROM recycled_moves v JOIN "MaterialInventory" i ON i."MaterialId" = v.general
                    GROUP BY v.general
                    UNION ALL
                    SELECT v.pile, 'Adjustment In', v.weight FROM recycled_moves v) x
                JOIN "MovementTypes" t ON t."Name" = x.kind
                CROSS JOIN (SELECT MIN("Id") AS "Id" FROM "Users") u
                WHERE u."Id" IS NOT NULL AND x.weight > 0;

                UPDATE "MaterialInventory" i
                SET "CurrentQuantity" = GREATEST(0, i."CurrentQuantity" - v.weight), "LastUpdated" = now()
                FROM (SELECT general, SUM(weight) AS weight FROM recycled_moves GROUP BY general) v
                WHERE i."MaterialId" = v.general;

                INSERT INTO "MaterialInventory" ("MaterialId", "CurrentQuantity", "LastUpdated")
                SELECT pile, weight, now() FROM recycled_moves
                ON CONFLICT ("MaterialId") DO UPDATE
                    SET "CurrentQuantity" = "MaterialInventory"."CurrentQuantity" + EXCLUDED."CurrentQuantity",
                        "LastUpdated" = now();

                DROP TABLE recycled_moves;

                -- The white and black roll formulas name their own colour's recycle. Written as
                -- a new version, as a change on the screen is: nothing is overwritten.
                DO $formulas$
                DECLARE
                    f RECORD;
                    fresh integer;
                BEGIN
                    FOR f IN
                        SELECT rf."Id", rf."RecipeFamilyId", rf."ColorId", p."Id" AS pile, g."Id" AS general
                        FROM "RollFormulas" rf
                        JOIN "Materials" p ON p."IsRecycledOutput" AND p."RecycledColorId" = rf."ColorId"
                        JOIN "Materials" g ON g."IsRecycledOutput" AND g."RecycledColorId" IS NULL
                        WHERE rf."IsCurrent"
                          AND EXISTS (SELECT 1 FROM "RollFormulaIngredients" i
                                      WHERE i."RollFormulaId" = rf."Id" AND i."MaterialId" = g."Id")
                          AND NOT EXISTS (SELECT 1 FROM "RollFormulaIngredients" i
                                          WHERE i."RollFormulaId" = rf."Id" AND i."MaterialId" = p."Id")
                    LOOP
                        UPDATE "RollFormulas" SET "IsCurrent" = FALSE WHERE "Id" = f."Id";

                        INSERT INTO "RollFormulas"
                            ("RecipeFamilyId", "ColorId", "VersionNumber", "IsCurrent", "CreatedByUserId", "CreatedAt", "Notes")
                        SELECT f."RecipeFamilyId", f."ColorId", MAX("VersionNumber") + 1, TRUE,
                               (SELECT MIN("Id") FROM "Users"), now(),
                               'Recycled material split by colour (section 19.72). The shares are the same.'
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
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Materials_Colors_RecycledColorId",
                table: "Materials");

            migrationBuilder.DropForeignKey(
                name: "FK_RecycledContainers_Materials_MaterialId",
                table: "RecycledContainers");

            migrationBuilder.DropIndex(
                name: "IX_RecycledContainers_MaterialId",
                table: "RecycledContainers");

            migrationBuilder.DropIndex(
                name: "ux_materials_recycled_colour",
                table: "Materials");

            migrationBuilder.DropIndex(
                name: "ux_materials_recycled_output",
                table: "Materials");

            migrationBuilder.DropCheckConstraint(
                name: "ck_materials_recycled_colour",
                table: "Materials");

            // One recycled material again. The stock moved to the white and black ones is not
            // moved back: going back over real work is a restore from the backup.
            migrationBuilder.Sql(
                """UPDATE "Materials" SET "IsRecycledOutput" = FALSE WHERE "RecycledColorId" IS NOT NULL;""");

            migrationBuilder.DropColumn(
                name: "MaterialId",
                table: "RecycledContainers");

            migrationBuilder.DropColumn(
                name: "RecycledColorId",
                table: "Materials");

            migrationBuilder.CreateIndex(
                name: "ux_materials_recycled_output",
                table: "Materials",
                column: "IsRecycledOutput",
                unique: true,
                filter: "\"IsRecycledOutput\"");
        }
    }
}
