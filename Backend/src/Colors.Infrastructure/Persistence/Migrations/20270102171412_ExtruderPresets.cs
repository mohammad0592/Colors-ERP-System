using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExtruderPresets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExtruderSetupId",
                table: "Rolls",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExtruderPresets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RecipeFamilyId = table.Column<int>(type: "integer", nullable: false),
                    Pressure = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    AverageHeat = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    Speed = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    TensionSpeed = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtruderPresets", x => x.Id);
                    table.CheckConstraint("ck_extruder_preset_above_zero", "\"Pressure\" > 0 AND \"AverageHeat\" > 0 AND \"Speed\" > 0 AND \"TensionSpeed\" > 0");
                    table.ForeignKey(
                        name: "FK_ExtruderPresets_RecipeFamilies_RecipeFamilyId",
                        column: x => x.RecipeFamilyId,
                        principalTable: "RecipeFamilies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExtruderPresets_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExtruderSetups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ShiftLineId = table.Column<int>(type: "integer", nullable: false),
                    RecipeVersionId = table.Column<int>(type: "integer", nullable: false),
                    PresetId = table.Column<int>(type: "integer", nullable: true),
                    Pressure = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: true),
                    AverageHeat = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: true),
                    Speed = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: true),
                    TensionSpeed = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: true),
                    SetByUserId = table.Column<int>(type: "integer", nullable: false),
                    SetAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtruderSetups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExtruderSetups_ExtruderPresets_PresetId",
                        column: x => x.PresetId,
                        principalTable: "ExtruderPresets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExtruderSetups_RecipeVersions_RecipeVersionId",
                        column: x => x.RecipeVersionId,
                        principalTable: "RecipeVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExtruderSetups_ShiftLines_ShiftLineId",
                        column: x => x.ShiftLineId,
                        principalTable: "ShiftLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExtruderSetups_Users_SetByUserId",
                        column: x => x.SetByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Rolls_ExtruderSetupId",
                table: "Rolls",
                column: "ExtruderSetupId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtruderPresets_CreatedByUserId",
                table: "ExtruderPresets",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "ux_extruder_presets_recipe_name",
                table: "ExtruderPresets",
                columns: new[] { "RecipeFamilyId", "Name" },
                unique: true,
                filter: "\"IsActive\"");

            migrationBuilder.CreateIndex(
                name: "IX_ExtruderSetups_PresetId",
                table: "ExtruderSetups",
                column: "PresetId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtruderSetups_RecipeVersionId",
                table: "ExtruderSetups",
                column: "RecipeVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtruderSetups_SetByUserId",
                table: "ExtruderSetups",
                column: "SetByUserId");

            migrationBuilder.CreateIndex(
                name: "ix_extruder_setups_line",
                table: "ExtruderSetups",
                columns: new[] { "ShiftLineId", "SetAt", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Rolls_ExtruderSetups_ExtruderSetupId",
                table: "Rolls",
                column: "ExtruderSetupId",
                principalTable: "ExtruderSetups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Rolls_ExtruderSetups_ExtruderSetupId",
                table: "Rolls");

            migrationBuilder.DropTable(
                name: "ExtruderSetups");

            migrationBuilder.DropTable(
                name: "ExtruderPresets");

            migrationBuilder.DropIndex(
                name: "IX_Rolls_ExtruderSetupId",
                table: "Rolls");

            migrationBuilder.DropColumn(
                name: "ExtruderSetupId",
                table: "Rolls");
        }
    }
}
