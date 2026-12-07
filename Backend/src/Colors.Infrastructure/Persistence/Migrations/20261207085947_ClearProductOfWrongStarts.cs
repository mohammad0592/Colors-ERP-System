using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClearProductOfWrongStarts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Rolls taken back out of the thermo as a wrong start before the product went
            // with it: they kept the product named as they went in, and the start screen
            // asks for one only when a roll has none — so each could only go in again as
            // the product it was put in by mistake. A roll never formed (no run left on
            // it) made nothing of that product; it is cleared, to be named again when the
            // roll really goes in.
            migrationBuilder.Sql(
                """
                UPDATE "Rolls" r
                SET "ProductId" = NULL
                WHERE r."ProductId" IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM "ThermoProductions" p WHERE p."RollId" = r."Id")
                  AND EXISTS (
                      SELECT 1 FROM "AuditLog" a
                      WHERE a."Action" = 'Thermo.UndoStart'
                        AND a."ObjectType" = 'Roll'
                        AND a."ObjectId" = r."Id");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: which product each roll was wrongly given is not kept.
        }
    }
}
