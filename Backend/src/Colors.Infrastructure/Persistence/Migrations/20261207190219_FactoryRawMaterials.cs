using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FactoryRawMaterials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ArabicName",
                table: "Materials",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            // The factory's own raw-material list, by its own codes, named in English and
            // Arabic (section 19.50). The materials already here that are the same thing are
            // recoded and renamed in place, so the recipes, the stock and every ticket that
            // names them keep pointing at them — and made active, since they are on the list
            // the factory uses. The rest are added, in kilograms. The generic
            // Coloring Agent is retired: the factory buys each colour on its own, and the
            // recipes that still name it are edited to the colour they use.
            //
            // A database seeded today has none of the old codes and no materials at all when
            // this runs; the seeder writes the new list itself, so here nothing matches and
            // nothing is added. A code already in use is never given twice.
            migrationBuilder.Sql(
                @"UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'GPPS0001', ""Name"" = 'GPPS Granules – Absorbent', ""ArabicName"" = 'حبيبات بولسترين امتصاص'
WHERE ""Code"" = 'MAT0001' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'GPPS0001');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'ADTALC', ""Name"" = 'Talc Powder', ""ArabicName"" = 'بودرة التالك'
WHERE ""Code"" = 'MAT0003' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADTALC');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'ADNU1811', ""Name"" = 'Nucleating Agent (Normal Foam)', ""ArabicName"" = 'مادة تعمل كنواة الفلين العادي'
WHERE ""Code"" = 'MAT0004' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADNU1811');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'ADMK901', ""Name"" = 'Absorbent Agent', ""ArabicName"" = 'مادة خاصة للامتصاص'
WHERE ""Code"" = 'MAT0005' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADMK901');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'ADAN001', ""Name"" = 'Antistatic Agent', ""ArabicName"" = 'ماده مضادة للكهرباء الساكنة AntistatiC'
WHERE ""Code"" = 'MAT0006' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADAN001');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'ADC001', ""Name"" = 'Black Colourant', ""ArabicName"" = 'صبغة لون أسود'
WHERE ""Code"" = 'MAT0008' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADC001');

UPDATE ""Materials"" SET ""IsActive"" = FALSE WHERE ""Code"" = 'MAT0007';

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'BUTAN', 'Liquid Butane Gas', 'غاز البيوتان السائل', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'BUTAN');

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'ADC001', 'Black Colourant', 'صبغة لون أسود', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADC001');

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'ADC002', 'Pale Lemon Yellow Colourant', 'صبغة لون أصفر ليموني الاشهب', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADC002');

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'ADC003', 'Green Colourant', 'صبغة لون أخضر', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADC003');

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'ADC004', 'Red Colourant', 'صبغة لون أحمر', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADC004');

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'ADC005', 'Dark Yellow Mixed Colourant (Tosaf)', 'صبغة مخلوطة أصفر غامق توساف', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADC005');

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'ADC006', 'Blue Colourant MS65794EU (Tosaf)', 'صبغه لون ازرق MS65794EU توساف', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADC006');

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'ADAN002', 'Antistatic + Absorbent Agent ST9237PS', 'ST9237PS ANTISTATIC ماده مضادة + امتصاص', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'ADAN002');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ArabicName",
                table: "Materials");
        }
    }
}
