using Colors.Domain.Constants;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Colors.Infrastructure.Persistence.Seed;

/// <summary>
/// The master data named in the specification, created the first time the system runs.
///
/// Runs in every environment: these are the factory's real lines, shifts, units,
/// colours and materials (specification sections 1, 2 and 4), not demo data.
///
/// **Each list is filled only while its table is empty.** An earlier version checked
/// row by row for a missing name, which quietly undid the administrator's work: rename
/// "Large Meal Box" to what the factory actually calls it and the next restart decided
/// the original was missing and created it again. A list is seeded once, and after that
/// it belongs to whoever maintains it.
/// </summary>
public static class MasterDataSeeder
{
    /// <summary>The packing issued by its weight — every bag (sections 19.39 and 19.54).</summary>
    private static readonly HashSet<string> WeighedPacking =
        ["PK00002", "PK00003", "PK00008", "PK00009", "PK00012", "PK00013"];

    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ColorsDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(MasterDataSeeder));

        var before = 0;
        var seededProducts = false;

        // --- The three lines (specification section 1) -----------------------
        // Only the thermo line records forming speed, feed distance and cycle time,
        // so only it is asked for them. Electricity is not here at all: the factory
        // has one meter for the building, so it is read once per shift.
        //
        // The other three say what each line does — which one a batch may start on,
        // which one forms bags, and which one appears on an issue ticket. Seeded as the
        // factory works today; each is a tick box in Master Data afterwards.
        var lines =
            new (string Name, bool Settings, bool Rolls, bool Bags, bool RawMaterial, bool Recycles)[]
        {
            ("Extruder", false, true, false, true, false),
            ("Thermo", true, false, true, false, false),
            ("Recycler", false, false, false, false, true),
        };

        if (!await db.ProductionLines.AnyAsync(cancellationToken))
        {
            foreach (var (name, settings, rolls, bags, rawMaterial, recycles) in lines)
            {
                db.ProductionLines.Add(new ProductionLine
                {
                    Name = name,
                    RecordsMachineSettings = settings,
                    MakesRolls = rolls,
                    FormsBags = bags,
                    TakesRawMaterial = rawMaterial,
                    Recycles = recycles,
                });
                before++;
            }
        }

        // --- Shifts A, B, C (specification section 2; confirmed by the factory)
        var shifts = new (string Name, TimeOnly Start, TimeOnly End)[]
        {
            ("A", new TimeOnly(8, 0), new TimeOnly(16, 0)),
            ("B", new TimeOnly(16, 0), new TimeOnly(0, 0)),
            ("C", new TimeOnly(0, 0), new TimeOnly(8, 0)),
        };
        if (!await db.Shifts.AnyAsync(cancellationToken))
        {
            foreach (var (name, start, end) in shifts)
            {
                db.Shifts.Add(new Shift { Name = name, StartTime = start, EndTime = end });
                before++;
            }
        }

        // --- Units ------------------------------------------------------------
        var units = new (string Name, string Symbol)[]
        {
            ("Kilogram", "kg"),
            ("Piece", "pcs"),
            ("Bag", "bag"),
            ("Pallet", "pallet"),
            ("Roll", "roll"),
        };
        if (!await db.Units.AnyAsync(cancellationToken))
        {
            foreach (var (name, symbol) in units)
            {
                db.Units.Add(new Unit { Name = name, Symbol = symbol });
                before++;
            }
        }

        // --- Material categories ----------------------------------------------
        // Only raw material goes out on an issue ticket. Packaging goes to the bench,
        // never comes back, and is counted by the system from what was produced
        // (specification sections 4 and 11).
        if (!await db.MaterialCategories.AnyAsync(cancellationToken))
        {
            var categories = new (string Name, bool IssuedOnTickets)[]
            {
                ("Raw Material", true),
                ("Packaging Material", false),
                ("Consumable", false),
            };

            foreach (var (name, issuedOnTickets) in categories)
            {
                db.MaterialCategories.Add(new MaterialCategory
                {
                    Name = name,
                    IssuedOnTickets = issuedOnTickets,
                });
                before++;
            }
        }

        // --- Colours, with the letters used inside roll codes ------------------
        // Any colour may be made on any recipe, black included (specification section 5).
        // The letter is unique and goes into the bag's product code; B was Black's first,
        // so Blue is U.
        var colors = new (string Name, string Code)[]
        {
            ("White", "W"),
            ("Green", "G"),
            ("Yellow", "Y"),
            ("Black", "B"),
            ("Blue", "U"),
            ("Red", "R"),
            ("Orange", "O"),
            ("Pink", "P"),
            ("Purple", "V"),
            ("Brown", "N"),
            ("Grey", "E"),
        };
        if (!await db.Colors.AnyAsync(cancellationToken))
        {
            foreach (var (name, code) in colors)
            {
                db.Colors.Add(new Color { Name = name, Code = code });
                before++;
            }
        }

        // --- Movement types (specification section 4) --------------------------
        // The direction is data, so a balance is SUM(Quantity × Direction) and a sign
        // error cannot be stored.
        if (!await db.MovementTypes.AnyAsync(cancellationToken))
        {
            foreach (var (name, direction) in MovementTypeNames.All)
            {
                db.MovementTypes.Add(new MovementType { Name = name, Direction = direction });
                before++;
            }
        }

        // --- Product types and products (specification section 4) --------------
        if (!await db.ProductTypes.AnyAsync(cancellationToken))
        {
            foreach (var name in new[] { "Plate", "Lunch Box", "Burger Box" })
            {
                db.ProductTypes.Add(new ProductType { Name = name });
                before++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        // The eight things the factory makes. There is no list of moulds beside them: the
        // mould is what shapes the product, so the product names it (section 19.9).
        //
        // A plate goes into a big bag holding two small ones; a box goes into the small
        // bag directly, with no large bag at all (specification section 10). The bags per
        // pallet are the factory's own: 15 for plates, 23 for lunch boxes, 30 and 40 for
        // the burger boxes. They are rows, so correcting one is an edit in Master Data.
        //
        // Each has its Arabic name for the bag's label, in the factory's own words — "lunch
        // box" is said in English on the floor, so it is written that way (section 19.33).
        var products = new (string Name, string Arabic, string Type, bool Abs, int Pieces, int SmallBags, int LargeBags, int PerPallet)[]
        {
            ("Normal Big Plate", "طبق كبير عادي", "Plate", false, 500, 2, 1, 15),
            ("Normal Small Plate", "طبق صغير عادي", "Plate", false, 500, 2, 1, 15),
            ("Absorbent Big Plate", "طبق امتصاص كبير", "Plate", true, 500, 2, 1, 15),
            ("Absorbent Small Plate", "طبق امتصاص صغير", "Plate", true, 500, 2, 1, 15),
            ("1-Compartment Lunch Box", "لانش بوكس غير مقطع", "Lunch Box", false, 250, 1, 0, 23),
            ("3-Compartment Lunch Box", "لانش بوكس مقطع", "Lunch Box", false, 250, 1, 0, 23),
            ("Large Burger Box", "علبة برغر كبيرة", "Burger Box", false, 250, 1, 0, 30),
            ("Small Burger Box", "علبة برغر صغيرة", "Burger Box", false, 250, 1, 0, 40),
        };

        // Only into an empty table, and only if the types are still the ones seeded above
        // — otherwise the names below would not find them. Each product's main recipe is
        // filled in by the recipe seeder, which runs next.
        if (!await db.Products.AnyAsync(cancellationToken))
        {
            foreach (var p in products)
            {
                var type = await db.ProductTypes.SingleOrDefaultAsync(t => t.Name == p.Type, cancellationToken);

                if (type is null)
                {
                    logger.LogWarning(
                        "Skipped seeding product {Product}: its product type has been renamed. " +
                        "Add it in Master Data.",
                        p.Name);
                    continue;
                }

                db.Products.Add(new Product
                {
                    Name = p.Name,
                    ArabicName = p.Arabic,
                    ProductTypeId = type.Id,
                    IsAbsorbent = p.Abs,
                    PiecesPerBag = p.Pieces,
                    SmallBagsPerBag = p.SmallBags,
                    LargeBagsPerBag = p.LargeBags,
                    BagsPerPallet = p.PerPallet,
                });
                before++;
                seededProducts = true;
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        // --- Product codes (specification section 19.25). Needs the products. ---
        // The factory's own list, as it gave it: the code on every bag of a product in a
        // colour, or in any colour for the burger boxes. Matched on the product's name and
        // the colour's letter; a product or colour that has been renamed or removed is
        // skipped, and its codes are typed in Master Data instead.
        //
        // "Mixed" (محير) is the one colour in the list the system did not have. It is
        // added with the codes, and only then, so deleting it later does not bring it back.
        if (!await db.ProductColourCodes.AnyAsync(cancellationToken))
        {
            if (!await db.Colors.AnyAsync(c => c.Code == "C", cancellationToken))
            {
                db.Colors.Add(new Color { Name = "Mixed", Code = "C" });
                before++;
                await db.SaveChangesAsync(cancellationToken);
            }

            var codes = new (string Product, string? Colour, string Code)[]
            {
                ("Absorbent Small Plate", "B", "AB250B"),
                ("Absorbent Small Plate", "G", "AB250G"),
                ("Absorbent Small Plate", "W", "AB250W"),
                ("Absorbent Small Plate", "Y", "AB250Y"),
                ("Absorbent Big Plate", "B", "AB500B"),
                ("Absorbent Big Plate", "U", "AB500BLUE"),
                ("Absorbent Big Plate", "C", "AB500C"),
                ("Absorbent Big Plate", "G", "AB500G"),
                ("Absorbent Big Plate", "W", "AB500W"),
                ("Absorbent Big Plate", "Y", "AB500Y"),
                ("1-Compartment Lunch Box", "B", "LB01B"),
                ("1-Compartment Lunch Box", "W", "LB01W"),
                ("3-Compartment Lunch Box", "B", "LB03B"),
                ("3-Compartment Lunch Box", "W", "LB03W"),
                ("Normal Small Plate", "B", "N250B"),
                ("Normal Small Plate", "C", "N250C"),
                ("Normal Small Plate", "G", "N250G"),
                ("Normal Small Plate", "P", "N250P"),
                ("Normal Small Plate", "W", "N250W"),
                ("Normal Small Plate", "Y", "N250Y"),
                ("Normal Big Plate", "B", "N500B"),
                ("Normal Big Plate", "U", "N500BL"),
                ("Normal Big Plate", "C", "N500C"),
                ("Normal Big Plate", "G", "N500G"),
                ("Normal Big Plate", "P", "N500P"),
                ("Normal Big Plate", "W", "N500W"),
                ("Normal Big Plate", "Y", "N500Y"),
                ("Large Burger Box", null, "BB"),
                ("Small Burger Box", null, "BS"),
            };

            var productIds = await db.Products.ToDictionaryAsync(p => p.Name, p => p.Id, cancellationToken);
            var colourIds = await db.Colors.ToDictionaryAsync(c => c.Code, c => c.Id, cancellationToken);

            foreach (var (product, colour, code) in codes)
            {
                if (!productIds.TryGetValue(product, out var productId))
                {
                    continue;
                }

                int? colourId = null;
                if (colour is not null)
                {
                    if (!colourIds.TryGetValue(colour, out var id))
                    {
                        continue;
                    }

                    colourId = id;
                }

                db.ProductColourCodes.Add(new ProductColourCode
                {
                    ProductId = productId,
                    ColorId = colourId,
                    Code = code,
                });
                before++;
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        // --- Materials (specification section 4). Needs the ids saved above. ---
        var kg = await db.Units.SingleAsync(u => u.Name == "Kilogram", cancellationToken);
        var piece = await db.Units.SingleAsync(u => u.Name == "Piece", cancellationToken);
        var raw = await db.MaterialCategories.SingleAsync(c => c.Name == "Raw Material", cancellationToken);
        var packaging = await db.MaterialCategories.SingleAsync(c => c.Name == "Packaging Material", cancellationToken);

        // CountedAs names the three the system works out for itself from what the shift
        // produced. Tape, shrink and the hood are used by length and by feel, so they
        // stay typed (specification section 10).
        //
        // The raw materials are the factory's own list, by its own codes, with their names in
        // English and Arabic (sections 19.50 and 19.72). Coloring Agent is the generic one the first
        // recipes were written with; the factory buys each colour on its own, so it is
        // seeded already retired — the recipes still name it until they are edited.
        var materials = new (string Code, string Name, string? ArabicName, int CategoryId, int UnitId, decimal? UnitWeight, CountedPackaging CountedAs)[]
        {
            ("GPPS0001", RawMaterialNames.Gpps, "حبيبات بولسترين امتصاص", raw.Id, kg.Id, null, CountedPackaging.None),
            ("GPPS0002", "GPPS Granules – Normal", "حبيبات بولسترين عادي", raw.Id, kg.Id, null, CountedPackaging.None),
            (RawMaterialNames.RecycledWhiteCode, "Recycled Granules – White", "مواد محببة لون ابيض", raw.Id, kg.Id, null, CountedPackaging.None),
            (RawMaterialNames.RecycledBlackCode, "Recycled Granules – Black", "مواد محببة لون أسود", raw.Id, kg.Id, null, CountedPackaging.None),
            // Not on the factory's list: recycled material of every other colour (19.72).
            ("MAT0002", "Recycled Material", null, raw.Id, kg.Id, null, CountedPackaging.None),
            ("REWORK", "Plastic Trimmings (Rework)", "زوائد البلاستيكية", raw.Id, kg.Id, null, CountedPackaging.None),
            ("BUTAN", "Liquid Butane Gas", "غاز البيوتان السائل", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADTALC", RawMaterialNames.Talc, "بودرة التالك", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADNU1811", RawMaterialNames.Nucleating, "مادة تعمل كنواة الفلين العادي", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADMK901", RawMaterialNames.Absorbent, "مادة خاصة للامتصاص", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADIP2696", "Anti-Breakage Agent (Foam)", "مادة تمنع تكسر الفلين", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADC001", "Black Colourant", "صبغة لون أسود", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADC002", "Pale Lemon Yellow Colourant", "صبغة لون أصفر ليموني الاشهب", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADC003", "Green Colourant", "صبغة لون أخضر", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADC004", "Red Colourant", "صبغة لون أحمر", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADC005", "Dark Yellow Mixed Colourant (Tosaf)", "صبغة مخلوطة أصفر غامق توساف", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADC006", "Blue Colourant MS65794EU (Tosaf)", "صبغه لون ازرق توساف MS65794EU", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADC007", "Red Colourant MS402319RED XPS MB (Tosaf)", "صبغه لون احمر توساف MS402319RED XPS MB", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADAN001", "Antistatic Agent", "ماده مضادة للكهرباء الساكنة AntistatiC", raw.Id, kg.Id, null, CountedPackaging.None),
            ("ADAN002", "Antistatic + Absorbent Agent ST9237PS", "ماده مضادة + امتصاص ST9237PS ANTISTATIC", raw.Id, kg.Id, null, CountedPackaging.None),
            ("MAT0007", RawMaterialNames.GenericColouring, null, raw.Id, kg.Id, null, CountedPackaging.None),
            // The packing is the factory's own list too, by its codes (section 19.54). Every
            // bag goes out by its weight (section 19.39), so the bags are kept in kg: the
            // required figure is the one the store moves by.
            ("PK00001", "Wooden Pallet", "مشتاح خشب", packaging.Id, piece.Id, null, CountedPackaging.WoodenPallet),
            ("PK00002", "Small Packing Bag", "كيس نايلون تغليف حجم صغير", packaging.Id, kg.Id, null, CountedPackaging.SmallBag),
            ("PK00003", "Large Packing Bag", "كيس نايلون تغليف حجم كبير", packaging.Id, kg.Id, null, CountedPackaging.LargeBag),
            ("PK00004", "Clear Tape", "لاصق شفاف", packaging.Id, piece.Id, null, CountedPackaging.None),
            ("PK00005", "Shrink Wrap Roll", "رول نايلون تغليف (شرنك)", packaging.Id, piece.Id, null, CountedPackaging.None),
            ("PK00006", "Pallet Hood Bag", "كيس طربوش للمشاتيح", packaging.Id, piece.Id, null, CountedPackaging.None),
            ("PK00007", "Thermal", "حراريه", packaging.Id, piece.Id, null, CountedPackaging.None),
            ("PK00008", "Inner Stiff Nylon Bag – Burger", "كيس نايلون ناشف داخلي تغليف بيرجر", packaging.Id, kg.Id, null, CountedPackaging.None),
            ("PK00009", "Outer Soft Nylon Bag – Burger", "كيس نايلون طري خارجي تغليف بيرجر", packaging.Id, kg.Id, null, CountedPackaging.None),
            ("PK00010", "Thermal Print Label", "ليبل طباعه حراريه", packaging.Id, piece.Id, null, CountedPackaging.None),
            ("PK00011", "Coloured Tape – Lunch Box Rolls", "لاصق ملون لرولات اللانش", packaging.Id, piece.Id, null, CountedPackaging.None),
            ("PK00012", "Inner Stiff Nylon Bag – Lunch Box", "كيس نايلون ناشف داخلي تغليف لنش بوكس", packaging.Id, kg.Id, null, CountedPackaging.None),
            ("PK00013", "Outer Soft Nylon Bag – Lunch Box", "كيس نايلون طري خارجي تغليف لنش بوكس", packaging.Id, kg.Id, null, CountedPackaging.None),
        };

        // Matched on the code rather than the name, so renaming a material is safe —
        // but still only into an empty table, so deleting one does not bring it back.
        if (!await db.Materials.AnyAsync(cancellationToken))
        {
            // White and black recycle are materials of their own (section 19.72), by the
            // letter of the colour, since its name may be rewritten.
            var recycledColours = await db.Colors
                .Where(c => c.Code == "W" || c.Code == "B")
                .ToDictionaryAsync(
                    c => c.Code == "W" ? RawMaterialNames.RecycledWhiteCode : RawMaterialNames.RecycledBlackCode,
                    c => c.Id,
                    cancellationToken);

            foreach (var (code, name, arabicName, categoryId, unitId, unitWeight, countedAs) in materials)
            {
                db.Materials.Add(new Material
                {
                    Code = code,
                    Name = name,
                    ArabicName = arabicName,
                    IsActive = code != "MAT0007",
                    CategoryId = categoryId,
                    BaseUnitId = unitId,
                    UnitWeight = unitWeight,
                    CountedAs = countedAs,
                    WeighedWhenIssued = WeighedPacking.Contains(code),
                    // What the recycler makes (specification section 11).
                    IsRecycledOutput = code == "MAT0002" || recycledColours.ContainsKey(code),
                    RecycledColorId = recycledColours.TryGetValue(code, out var colourId) ? colourId : null,
                });
                before++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        if (before > 0)
        {
            logger.LogInformation(
                "Seeded {Count} master data rows{Products}.",
                before,
                seededProducts ? " including the products" : string.Empty);
        }
    }
}
