using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartialDispatch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PalletDispatchId",
                table: "BagPalletAssignments",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PalletDispatches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WoodenPalletId = table.Column<int>(type: "integer", nullable: false),
                    DispatchedByUserId = table.Column<int>(type: "integer", nullable: false),
                    DispatchedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BagCount = table.Column<int>(type: "integer", nullable: false),
                    PieceCount = table.Column<int>(type: "integer", nullable: false),
                    Weight = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    EmptiedPallet = table.Column<bool>(type: "boolean", nullable: false),
                    ReversedByUserId = table.Column<int>(type: "integer", nullable: true),
                    ReversedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PalletDispatches", x => x.Id);
                    table.CheckConstraint("ck_pallet_dispatches_bags", "\"BagCount\" > 0");
                    table.CheckConstraint("ck_pallet_dispatches_reversal_complete", "(\"ReversedAt\" IS NULL AND \"ReversedByUserId\" IS NULL AND \"ReversalReason\" IS NULL) OR (\"ReversedAt\" IS NOT NULL AND \"ReversedByUserId\" IS NOT NULL AND \"ReversalReason\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_PalletDispatches_Users_DispatchedByUserId",
                        column: x => x.DispatchedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PalletDispatches_Users_ReversedByUserId",
                        column: x => x.ReversedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PalletDispatches_WoodenPallets_WoodenPalletId",
                        column: x => x.WoodenPalletId,
                        principalTable: "WoodenPallets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BagPalletAssignments_PalletDispatchId",
                table: "BagPalletAssignments",
                column: "PalletDispatchId");

            migrationBuilder.CreateIndex(
                name: "IX_PalletDispatches_DispatchedByUserId",
                table: "PalletDispatches",
                column: "DispatchedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PalletDispatches_ReversedByUserId",
                table: "PalletDispatches",
                column: "ReversedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PalletDispatches_WoodenPalletId",
                table: "PalletDispatches",
                column: "WoodenPalletId");

            migrationBuilder.CreateIndex(
                name: "ix_pallet_dispatches_when",
                table: "PalletDispatches",
                columns: new[] { "DispatchedAt", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_BagPalletAssignments_PalletDispatches_PalletDispatchId",
                table: "BagPalletAssignments",
                column: "PalletDispatchId",
                principalTable: "PalletDispatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BagPalletAssignments_PalletDispatches_PalletDispatchId",
                table: "BagPalletAssignments");

            migrationBuilder.DropTable(
                name: "PalletDispatches");

            migrationBuilder.DropIndex(
                name: "IX_BagPalletAssignments_PalletDispatchId",
                table: "BagPalletAssignments");

            migrationBuilder.DropColumn(
                name: "PalletDispatchId",
                table: "BagPalletAssignments");
        }
    }
}
