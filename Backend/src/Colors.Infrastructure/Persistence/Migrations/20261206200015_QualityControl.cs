using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class QualityControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MaxPieceWeight",
                table: "Products",
                type: "numeric(9,3)",
                precision: 9,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MinPieceWeight",
                table: "Products",
                type: "numeric(9,3)",
                precision: 9,
                scale: 3,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "QualitySamples",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ThermoProductionId = table.Column<int>(type: "integer", nullable: false),
                    SampleNumber = table.Column<int>(type: "integer", nullable: false),
                    PieceWeight = table.Column<decimal>(type: "numeric(9,3)", precision: 9, scale: 3, nullable: false),
                    Cut = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Solid = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Colour = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    MinPieceWeight = table.Column<decimal>(type: "numeric(9,3)", precision: 9, scale: 3, nullable: false),
                    MaxPieceWeight = table.Column<decimal>(type: "numeric(9,3)", precision: 9, scale: 3, nullable: false),
                    Passed = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TakenByUserId = table.Column<int>(type: "integer", nullable: false),
                    TakenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QualitySamples", x => x.Id);
                    table.CheckConstraint("ck_quality_samples_range", "\"MinPieceWeight\" > 0 AND \"MaxPieceWeight\" >= \"MinPieceWeight\"");
                    table.CheckConstraint("ck_quality_samples_weight_positive", "\"PieceWeight\" > 0");
                    table.ForeignKey(
                        name: "FK_QualitySamples_ThermoProductions_ThermoProductionId",
                        column: x => x.ThermoProductionId,
                        principalTable: "ThermoProductions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_QualitySamples_Users_TakenByUserId",
                        column: x => x.TakenByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_piece_weight_range",
                table: "Products",
                sql: "(\"MinPieceWeight\" IS NULL AND \"MaxPieceWeight\" IS NULL) OR (\"MinPieceWeight\" > 0 AND \"MaxPieceWeight\" >= \"MinPieceWeight\")");

            migrationBuilder.CreateIndex(
                name: "IX_QualitySamples_TakenByUserId",
                table: "QualitySamples",
                column: "TakenByUserId");

            migrationBuilder.CreateIndex(
                name: "ux_quality_samples_run_number",
                table: "QualitySamples",
                columns: new[] { "ThermoProductionId", "SampleNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QualitySamples");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_piece_weight_range",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "MaxPieceWeight",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "MinPieceWeight",
                table: "Products");
        }
    }
}
