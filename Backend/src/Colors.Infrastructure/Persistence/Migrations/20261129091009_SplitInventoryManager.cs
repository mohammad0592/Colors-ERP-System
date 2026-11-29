using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Inventory Manager becomes two roles (specification section 19.37): Inventory
    /// Manager - P, for everything in the store but the raw material, and Inventory Manager
    /// - R, for the raw material only.
    ///
    /// Everyone who was an Inventory Manager is given both, so nobody loses anything they
    /// could do the day before; the administrator then takes one off whoever should only
    /// have the other. Shift records that listed the old role as a job somebody did list
    /// both. Data only: the tables do not change.
    /// </summary>
    public partial class SplitInventoryManager : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The new roles first: the people moving onto them need them to exist, and the
            // seeder that would otherwise make them only runs once the API starts.
            migrationBuilder.Sql(
                """
                INSERT INTO "Roles" ("Name", "NormalizedName", "ConcurrencyStamp", "Description")
                SELECT v.name, UPPER(v.name), gen_random_uuid()::text, v.description
                FROM (VALUES
                    ('InventoryManagerP', 'Store, all but raw material: receives packing and consumables; sees rolls, bags and pallets.'),
                    ('InventoryManagerR', 'Store, raw material only: receives it, issues it on tickets, takes the leftover back.')
                ) AS v(name, description)
                WHERE NOT EXISTS (SELECT 1 FROM "Roles" r WHERE r."Name" = v.name);

                INSERT INTO "UserRoles" ("UserId", "RoleId")
                SELECT ur."UserId", split."Id"
                FROM "UserRoles" ur
                JOIN "Roles" gone ON gone."Id" = ur."RoleId" AND gone."Name" = 'InventoryManager'
                JOIN "Roles" split ON split."Name" IN ('InventoryManagerP', 'InventoryManagerR')
                ON CONFLICT DO NOTHING;

                INSERT INTO "ShiftWorkerRoles" ("ShiftWorkerId", "RoleId")
                SELECT swr."ShiftWorkerId", split."Id"
                FROM "ShiftWorkerRoles" swr
                JOIN "Roles" gone ON gone."Id" = swr."RoleId" AND gone."Name" = 'InventoryManager'
                JOIN "Roles" split ON split."Name" IN ('InventoryManagerP', 'InventoryManagerR')
                ON CONFLICT DO NOTHING;

                DELETE FROM "ShiftWorkerRoles"
                WHERE "RoleId" IN (SELECT "Id" FROM "Roles" WHERE "Name" = 'InventoryManager');

                DELETE FROM "UserRoles"
                WHERE "RoleId" IN (SELECT "Id" FROM "Roles" WHERE "Name" = 'InventoryManager');

                DELETE FROM "RoleClaims"
                WHERE "RoleId" IN (SELECT "Id" FROM "Roles" WHERE "Name" = 'InventoryManager');

                DELETE FROM "Roles" WHERE "Name" = 'InventoryManager';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not undone. Once the administrator has given someone only one of the two, who
            // held the old role is gone, and guessing it back would hand people a job they
            // were never given. A database that has to go back restores the backup
            // Migrate.ps1 takes first.
        }
    }
}
