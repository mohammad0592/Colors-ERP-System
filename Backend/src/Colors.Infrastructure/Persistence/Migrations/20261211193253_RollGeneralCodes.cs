using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RollGeneralCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GeneralCode",
                table: "Rolls",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RollGeneralCodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RecipeFamilyId = table.Column<int>(type: "integer", nullable: false),
                    ColorId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ArabicName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RollGeneralCodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RollGeneralCodes_Colors_ColorId",
                        column: x => x.ColorId,
                        principalTable: "Colors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RollGeneralCodes_RecipeFamilies_RecipeFamilyId",
                        column: x => x.RecipeFamilyId,
                        principalTable: "RecipeFamilies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RollGeneralCodes_ColorId",
                table: "RollGeneralCodes",
                column: "ColorId");

            migrationBuilder.CreateIndex(
                name: "ux_roll_general_codes_code",
                table: "RollGeneralCodes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_roll_general_codes_kind",
                table: "RollGeneralCodes",
                columns: new[] { "RecipeFamilyId", "ColorId" },
                unique: true);

            // The factory's general codes for kinds of roll (section 19.55), for a database
            // that has its main recipes and colours already; one set up from nothing has
            // neither yet, and the seeder writes the list. Then every roll already made is
            // given the code of its kind — the kind it was made as, which is all it can be.
            migrationBuilder.Sql(
                @"INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN03Y', 'رول عادي لون اصفر غامق'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'N' AND f.""IsActive"" AND c.""Name"" = 'Yellow'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN03Y')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN03W', 'رول عادي لون ابيض'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'N' AND f.""IsActive"" AND c.""Name"" = 'White'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN03W')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN03LY', 'رول عادي لون محير'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'N' AND f.""IsActive"" AND c.""Name"" = 'Mixed'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN03LY')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN03OR', 'رول عادي لون برتقالي'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'N' AND f.""IsActive"" AND c.""Name"" = 'Orange'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN03OR')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN03LP', 'رول عادي لون زهري'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'N' AND f.""IsActive"" AND c.""Name"" = 'Pink'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN03LP')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN03G', 'رول عادي لون اخضر'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'N' AND f.""IsActive"" AND c.""Name"" = 'Green'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN03G')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN03B', 'رول عادي لون اسود'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'N' AND f.""IsActive"" AND c.""Name"" = 'Black'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN03B')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN03BLUE', 'رول عادي لون ازرق'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'N' AND f.""IsActive"" AND c.""Name"" = 'Blue'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN03BLUE')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN02Y', 'رول لنش بوكس لون اصفر'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'LN' AND f.""IsActive"" AND c.""Name"" = 'Yellow'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN02Y')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN02W', 'رول لنش بوكس لون ابيض'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'LN' AND f.""IsActive"" AND c.""Name"" = 'White'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN02W')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHN02B', 'رول لنش بوكس لون اسود'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'LN' AND f.""IsActive"" AND c.""Name"" = 'Black'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHN02B')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHAB04W', 'رول امتصاص لون ابيض'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'Abs' AND f.""IsActive"" AND c.""Name"" = 'White'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHAB04W')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHAB04Y', 'رول امتصاص لون اصفر عزيزه'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'Abs' AND f.""IsActive"" AND c.""Name"" = 'Yellow'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHAB04Y')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHAB04R', 'رول امتصاص لون احمر'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'Abs' AND f.""IsActive"" AND c.""Name"" = 'Red'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHAB04R')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHAB04G', 'رول امتصاص لون اخضر'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'Abs' AND f.""IsActive"" AND c.""Name"" = 'Green'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHAB04G')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHAB04C', 'رول امتصاص لون محير'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'Abs' AND f.""IsActive"" AND c.""Name"" = 'Mixed'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHAB04C')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHAB04BLUE', 'رول امتصاص لون ازرق'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'Abs' AND f.""IsActive"" AND c.""Name"" = 'Blue'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHAB04BLUE')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

INSERT INTO ""RollGeneralCodes"" (""RecipeFamilyId"", ""ColorId"", ""Code"", ""ArabicName"")
SELECT f.""Id"", c.""Id"", 'SHAB04B', 'رول امتصاص لون اسود'
FROM ""RecipeFamilies"" f, ""Colors"" c
WHERE f.""Code"" = 'Abs' AND f.""IsActive"" AND c.""Name"" = 'Black'
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" WHERE ""Code"" = 'SHAB04B')
  AND NOT EXISTS (SELECT 1 FROM ""RollGeneralCodes"" g WHERE g.""RecipeFamilyId"" = f.""Id"" AND g.""ColorId"" = c.""Id"");

UPDATE ""Rolls"" r SET ""GeneralCode"" = g.""Code""
FROM ""RecipeVersions"" v, ""RollGeneralCodes"" g
WHERE v.""Id"" = r.""RecipeVersionId"" AND g.""RecipeFamilyId"" = v.""RecipeFamilyId"" AND g.""ColorId"" = r.""ColorId""
  AND r.""GeneralCode"" IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RollGeneralCodes");

            migrationBuilder.DropColumn(
                name: "GeneralCode",
                table: "Rolls");
        }
    }
}
