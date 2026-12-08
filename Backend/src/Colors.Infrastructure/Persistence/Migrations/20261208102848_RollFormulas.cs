using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RollFormulas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RollFormulas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RecipeFamilyId = table.Column<int>(type: "integer", nullable: false),
                    ColorId = table.Column<int>(type: "integer", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RollFormulas", x => x.Id);
                    table.CheckConstraint("ck_roll_formulas_version_positive", "\"VersionNumber\" > 0");
                    table.ForeignKey(
                        name: "FK_RollFormulas_Colors_ColorId",
                        column: x => x.ColorId,
                        principalTable: "Colors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RollFormulas_RecipeFamilies_RecipeFamilyId",
                        column: x => x.RecipeFamilyId,
                        principalTable: "RecipeFamilies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RollFormulas_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RollFormulaIngredients",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RollFormulaId = table.Column<int>(type: "integer", nullable: false),
                    MaterialId = table.Column<int>(type: "integer", nullable: false),
                    Percentage = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    AddedOnTop = table.Column<bool>(type: "boolean", nullable: false),
                    IsResin = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RollFormulaIngredients", x => x.Id);
                    table.CheckConstraint("ck_roll_formula_ingredients_positive", "\"Percentage\" > 0");
                    table.ForeignKey(
                        name: "FK_RollFormulaIngredients_Materials_MaterialId",
                        column: x => x.MaterialId,
                        principalTable: "Materials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RollFormulaIngredients_RollFormulas_RollFormulaId",
                        column: x => x.RollFormulaId,
                        principalTable: "RollFormulas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RollFormulaIngredients_MaterialId",
                table: "RollFormulaIngredients",
                column: "MaterialId");

            migrationBuilder.CreateIndex(
                name: "ux_roll_formula_ingredients_material",
                table: "RollFormulaIngredients",
                columns: new[] { "RollFormulaId", "MaterialId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RollFormulas_ColorId",
                table: "RollFormulas",
                column: "ColorId");

            migrationBuilder.CreateIndex(
                name: "IX_RollFormulas_CreatedByUserId",
                table: "RollFormulas",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "ux_roll_formulas_current",
                table: "RollFormulas",
                columns: new[] { "RecipeFamilyId", "ColorId" },
                unique: true,
                filter: "\"IsCurrent\"");

            migrationBuilder.CreateIndex(
                name: "ux_roll_formulas_version",
                table: "RollFormulas",
                columns: new[] { "RecipeFamilyId", "ColorId", "VersionNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RollFormulaIngredients");

            migrationBuilder.DropTable(
                name: "RollFormulas");
        }
    }
}
