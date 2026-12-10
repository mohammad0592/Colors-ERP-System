using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Colors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FactoryPackingMaterials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The factory's own packing list, by its own codes, named in English and Arabic
            // (section 19.54). The materials already here that are the same thing are recoded
            // and renamed in place, so the stock, the tickets and the packaging counts that
            // name them keep pointing at them; the rest are added. Every bag goes out by its
            // weight and is kept in kg; the rest are counted, in pieces.
            //
            // A database seeded today has no materials when this runs, so nothing matches and
            // nothing is added: the seeder writes the new list itself. A code already in use
            // is never given twice, nor a counted-as one a second time.
            migrationBuilder.Sql(
                @"UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'PK00001', ""Name"" = 'Wooden Pallet', ""ArabicName"" = 'مشتاح خشب'
WHERE ""Code"" = 'MAT0014' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00001');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'PK00002', ""Name"" = 'Small Packing Bag', ""ArabicName"" = 'كيس نايلون تغليف حجم صغير'
WHERE ""Code"" = 'MAT0013' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00002');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'PK00003', ""Name"" = 'Large Packing Bag', ""ArabicName"" = 'كيس نايلون تغليف حجم كبير'
WHERE ""Code"" = 'MAT0012' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00003');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'PK00004', ""Name"" = 'Clear Tape', ""ArabicName"" = 'لاصق شفاف'
WHERE ""Code"" = 'MAT0009' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00004');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'PK00005', ""Name"" = 'Shrink Wrap Roll', ""ArabicName"" = 'رول نايلون تغليف (شرنك)'
WHERE ""Code"" = 'MAT0010' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00005');

UPDATE ""Materials"" SET ""IsActive"" = TRUE, ""Code"" = 'PK00006', ""Name"" = 'Pallet Hood Bag', ""ArabicName"" = 'كيس طربوش للمشاتيح'
WHERE ""Code"" = 'MAT0011' AND NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00006');

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00001', 'Wooden Pallet', 'مشتاح خشب', c.""Id"", u.""Id"", 0, 'WoodenPallet', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Piece' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00001')
  AND ('WoodenPallet' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'WoodenPallet'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00002', 'Small Packing Bag', 'كيس نايلون تغليف حجم صغير', c.""Id"", u.""Id"", 0, 'SmallBag', FALSE, TRUE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00002')
  AND ('SmallBag' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'SmallBag'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00003', 'Large Packing Bag', 'كيس نايلون تغليف حجم كبير', c.""Id"", u.""Id"", 0, 'LargeBag', FALSE, TRUE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00003')
  AND ('LargeBag' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'LargeBag'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00004', 'Clear Tape', 'لاصق شفاف', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Piece' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00004')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00005', 'Shrink Wrap Roll', 'رول نايلون تغليف (شرنك)', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Piece' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00005')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00006', 'Pallet Hood Bag', 'كيس طربوش للمشاتيح', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Piece' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00006')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00007', 'Thermal', 'حراريه', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Piece' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00007')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00008', 'Inner Stiff Nylon Bag – Burger', 'كيس نايلون ناشف داخلي تغليف بيرجر', c.""Id"", u.""Id"", 0, 'None', FALSE, TRUE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00008')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00009', 'Outer Soft Nylon Bag – Burger', 'كيس نايلون طري خارجي تغليف بيرجر', c.""Id"", u.""Id"", 0, 'None', FALSE, TRUE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00009')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00010', 'Thermal Print Label', 'ليبل طباعه حراريه', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Piece' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00010')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00011', 'Coloured Tape – Lunch Box Rolls', 'لاصق ملون لرولات اللانش', c.""Id"", u.""Id"", 0, 'None', FALSE, FALSE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Piece' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00011')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00012', 'Inner Stiff Nylon Bag – Lunch Box', 'كيس نايلون ناشف داخلي تغليف لنش بوكس', c.""Id"", u.""Id"", 0, 'None', FALSE, TRUE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00012')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));

INSERT INTO ""Materials""
    (""Code"", ""Name"", ""ArabicName"", ""CategoryId"", ""BaseUnitId"", ""MinQuantity"", ""CountedAs"",
     ""IsRecycledOutput"", ""WeighedWhenIssued"", ""BarcodeTracked"", ""IsActive"")
SELECT 'PK00013', 'Outer Soft Nylon Bag – Lunch Box', 'كيس نايلون طري خارجي تغليف لنش بوكس', c.""Id"", u.""Id"", 0, 'None', FALSE, TRUE, FALSE, TRUE
FROM (SELECT ""Id"" FROM ""MaterialCategories"" WHERE NOT ""IssuedOnTickets"" ORDER BY ""Id"" LIMIT 1) c,
     (SELECT ""Id"" FROM ""Units"" WHERE ""Name"" = 'Kilogram' LIMIT 1) u
WHERE NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""Code"" = 'PK00013')
  AND ('None' = 'None' OR NOT EXISTS (SELECT 1 FROM ""Materials"" WHERE ""CountedAs"" = 'None'));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the old codes and names are not kept.
        }
    }
}
