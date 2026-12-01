using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PagedListIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_audit_when",
                table: "AuditLog");

            migrationBuilder.CreateIndex(
                name: "ix_wooden_pallets_paged",
                table: "WoodenPallets",
                columns: new[] { "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "ix_rolls_paged",
                table: "Rolls",
                columns: new[] { "ProducedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "ix_recycler_productions_paged",
                table: "RecyclerProductions",
                columns: new[] { "RecordedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "ix_produced_bags_paged",
                table: "ProducedBags",
                columns: new[] { "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "ix_material_movements_paged",
                table: "MaterialInventoryMovements",
                columns: new[] { "MovementDate", "Id" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_when",
                table: "AuditLog",
                columns: new[] { "Timestamp", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_wooden_pallets_paged",
                table: "WoodenPallets");

            migrationBuilder.DropIndex(
                name: "ix_rolls_paged",
                table: "Rolls");

            migrationBuilder.DropIndex(
                name: "ix_recycler_productions_paged",
                table: "RecyclerProductions");

            migrationBuilder.DropIndex(
                name: "ix_produced_bags_paged",
                table: "ProducedBags");

            migrationBuilder.DropIndex(
                name: "ix_material_movements_paged",
                table: "MaterialInventoryMovements");

            migrationBuilder.DropIndex(
                name: "ix_audit_when",
                table: "AuditLog");

            migrationBuilder.CreateIndex(
                name: "ix_audit_when",
                table: "AuditLog",
                column: "Timestamp");
        }
    }
}
