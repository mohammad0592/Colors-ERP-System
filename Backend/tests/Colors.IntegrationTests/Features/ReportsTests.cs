using ClosedXML.Excel;
using Colors.Application.Features.Pallets;
using Colors.Application.Features.Production;
using Colors.Application.Features.Recycler;
using Colors.Application.Features.Reports;
using Colors.Application.Features.Thermo;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Reports;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.Pallets;
using Colors.Infrastructure.Services.Production;
using Colors.Infrastructure.Services.Recycler;
using Colors.Infrastructure.Services.Reports;
using Colors.Infrastructure.Services.Thermo;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// Reports (specification section 13).
///
/// Every figure is read from records that already exist, so these tests build a real
/// shift through the real services and then check the report says what the shift did.
/// A report that agreed with a fixture but not with the factory would be worthless.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class ReportsTests(DatabaseFixture fixture)
{
    private static ReportsService NewService(ColorsDbContext db) => new(db);

    /// <summary>
    /// A recipe of 65% GPPS on the base, with talc at 1% on top — the shape of the
    /// factory's own recipes (specification section 5).
    /// </summary>
    private static async Task<RecipeVersion> RecipeAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        string suffix)
    {
        var productType = await db.ProductTypes.FirstAsync();

        var family = new RecipeFamily
        {
            Name = $"Family {suffix}",
            Code = "N",
            Versions =
            [
                new RecipeVersion
                {
                    RecipeNumber = TestSequences.NextRecipeNumber(),
                    VersionNumber = 1,
                    Status = RecipeVersionStatus.Current,
                    CreatedByUserId = ids.UserId,
                    CreatedAt = DateTimeOffset.UtcNow,
                    Ingredients =
                    [
                        // The base resin: these two are the 100% everything else is a
                        // share of.
                        new RecipeIngredient
                        {
                            MaterialId = ids.GppsId,
                            IsBaseResin = true,
                            TargetPercentage = 100m,
                        },
                        new RecipeIngredient
                        {
                            MaterialId = ids.TalcId,
                            IsBaseResin = false,
                            TargetPercentage = 1m,
                        },
                    ],
                },
            ],
        };

        db.RecipeFamilies.Add(family);
        await db.SaveChangesAsync();

        return family.Versions[0];
    }

    /// <summary>A roll made to the given recipe, weighed, formed and counted.</summary>
    private static async Task FormedRollAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        RecipeVersion recipe,
        decimal rollWeight,
        int bagCount,
        decimal pieceWeight)
    {
        var colour = await TestSequences.ColourAsync(db);

        var production = new ProductionService(
            db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var thermo = new ThermoService(
            db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

        var roll = await production.LogRollAsync(
            db, new CreateRollRequest(ids.ShiftLineId, recipe.Id, colour.Id, ids.NormalProductId, null, null),
            ids.UserId);
        Assert.True(roll.IsSuccess, roll.Message);

        await production.MeasureRollAsync(roll.Value!.Id, new MeasureRollRequest(rollWeight, 1200m), ids.UserId);
        var measured = await production.SaveTestReportAsync(
            roll.Value!.Id,
            new SaveRollTestRequest(9m, 1.2m, 1.2m, 1.2m, 1.2m, null),
            ids.UserId);

        // Loud, because a roll weight outside the 50–150 kg range is refused here and a
        // silent failure would surface much later as a puzzling report.
        Assert.True(measured.IsSuccess, measured.Message);

        var run = await thermo.StartRunAsync(
            new StartThermoRunRequest(null, roll.Value.Id, ids.ThermoShiftLineId, null, null),
            ids.UserId);
        Assert.True(run.IsSuccess, run.Message);

        await thermo.FinishRunAsync(
            run.Value!.Id, new FinishThermoRunRequest(run.Value.StartedAt.AddMinutes(45)));

        var counted = await thermo.SaveTestReportAsync(
            run.Value.Id,
            new SaveThermoTestRequest(bagCount, pieceWeight, 10m, 0m, null),
            ids.UserId);

        Assert.True(counted.IsSuccess, counted.Message);
    }

    [Fact]
    public async Task The_shift_summary_uses_each_rolls_own_plate_weight()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "RPT5");
        var recipe = await RecipeAsync(db, ids, "RPT5");

        // Two rolls of the same product, measured at different plate weights — the one
        // thing section 13 says to watch, because a shared figure would rewrite the loss.
        // 100 kg roll → 5,000 plates at 10 g = 50 kg product, 50 kg lost.
        await FormedRollAsync(db, ids, recipe, 100m, 10, 10m);
        // 100 kg roll → 5,000 plates at 8 g = 40 kg product, 60 kg lost.
        await FormedRollAsync(db, ids, recipe, 100m, 10, 8m);

        var report = await NewService(db).GetShiftSummaryAsync(ids.ShiftReportId);
        Assert.True(report.IsSuccess, report.Message);

        Assert.Equal(2, report.Value!.RollsFormed);
        Assert.Equal(200m, report.Value.RollWeightUsed);
        Assert.Equal(20, report.Value.BagCount);
        Assert.Equal(10_000, report.Value.PieceCount);

        // 50 + 40, not 10,000 × one shared plate weight.
        Assert.Equal(90m, report.Value.ProductWeight);
        Assert.Equal(110m, report.Value.LossWeight);
        Assert.Equal(55m, report.Value.LossPercentage);
    }

    [Fact]
    public async Task The_shift_summary_breaks_down_by_product()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "RPT6");
        var recipe = await RecipeAsync(db, ids, "RPT6");

        await FormedRollAsync(db, ids, recipe, 100m, 10, 10m);

        var report = await NewService(db).GetShiftSummaryAsync(ids.ShiftReportId);

        var product = Assert.Single(report.Value!.Products);
        Assert.Equal(1, product.RollsUsed);
        Assert.Equal(100m, product.RollWeightUsed);
        Assert.Equal(50m, product.ProductWeight);
        Assert.Equal(50m, product.LossWeight);
        Assert.Equal(50m, product.LossPercentage);
    }

    [Fact]
    public async Task The_shift_summary_carries_the_packing_and_recycling_sides()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "RPT7");

        // Only one material may be the recycled output, and the suite shares a database.
        var material = await db.Materials.FirstOrDefaultAsync(m => m.IsRecycledOutput);
        if (material is null)
        {
            var category = await db.MaterialCategories.FirstAsync(c => c.IssuedOnTickets);
            var unit = await db.Units.FirstAsync(u => u.Name == "Kilogram");
            material = new Domain.Entities.MasterData.Material
            {
                Code = "RRPT7",
                Name = "Recycled Material",
                CategoryId = category.Id,
                BaseUnitId = unit.Id,
                MinQuantity = 0,
                IsRecycledOutput = true,
            };
            db.Materials.Add(material);
            await db.SaveChangesAsync();
        }

        var line = new Domain.Entities.MasterData.ProductionLine
        {
            Name = "Recycler RPT7",
            Recycles = true,
        };
        db.ProductionLines.Add(line);
        await db.SaveChangesAsync();

        var report = await db.ShiftReports
            .Include(r => r.Lines)
            .FirstAsync(r => r.Id == ids.ShiftReportId);

        var shiftLine = new Domain.Entities.Shifts.ShiftLine { ProductionLineId = line.Id };
        report.Lines.Add(shiftLine);
        await db.SaveChangesAsync();

        // Two containers this shift, 175 kg between them (section 19.48).
        var recycler = new RecyclerService(db, new StockLedger(db, TimeProvider.System), TimeProvider.System, FactoryData.Clock);
        var colour = await TestSequences.ColourAsync(db);
        await recycler.AddAsync(new AddRecycledContainerRequest(shiftLine.Id, colour.Id, 100m, null), ids.UserId);
        await recycler.AddAsync(new AddRecycledContainerRequest(shiftLine.Id, colour.Id, 75m, null), ids.UserId);

        var summary = await NewService(db).GetShiftSummaryAsync(ids.ShiftReportId);

        Assert.Equal(175m, summary.Value!.RecycledMaterialProduced);
    }

    [Fact]
    public async Task A_shift_that_did_nothing_reports_nothing_rather_than_failing()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "RPT8");

        var summary = await NewService(db).GetShiftSummaryAsync(ids.ShiftReportId);

        Assert.True(summary.IsSuccess, summary.Message);
        Assert.Empty(summary.Value!.Products);

        // Not zero percent, which would read as a shift that wasted nothing.
        Assert.Null(summary.Value.LossPercentage);
    }

    /// <summary>The day the factory this test built worked on.</summary>
    private static async Task<DateOnly> DayOfAsync(ColorsDbContext db, FactoryData.Ids ids) =>
        await db.ShiftReports
            .Where(r => r.Id == ids.ShiftReportId)
            .Select(r => r.ProductionDate)
            .FirstAsync();

    [Fact]
    public async Task A_shift_that_does_not_exist_is_not_found()
    {
        await using var db = fixture.CreateContext();

        var summary = await NewService(db).GetShiftSummaryAsync(999_999);

        Assert.False(summary.IsSuccess);
        Assert.Equal(Application.Common.Models.ErrorCode.NotFound, summary.ErrorCode);
    }

    // ---------- the recycle shift report (section 19.68) ----------

    /// <summary>A recycling line on the shift, with the material its output goes into.</summary>
    private static async Task<int> RecyclerLineAsync(ColorsDbContext db, FactoryData.Ids ids, string suffix)
    {
        // Only one material may be the recycled output, and the suite shares a database.
        if (!await db.Materials.AnyAsync(m => m.IsRecycledOutput))
        {
            var category = await db.MaterialCategories.FirstAsync(c => c.IssuedOnTickets);
            var unit = await db.Units.FirstAsync(u => u.Name == "Kilogram");
            db.Materials.Add(new Domain.Entities.MasterData.Material
            {
                Code = $"R{suffix}",
                Name = "Recycled Material",
                CategoryId = category.Id,
                BaseUnitId = unit.Id,
                MinQuantity = 0,
                IsRecycledOutput = true,
            });
        }

        var shiftLine = new Domain.Entities.Shifts.ShiftLine
        {
            ShiftReportId = ids.ShiftReportId,
            ProductionLine = new Domain.Entities.MasterData.ProductionLine { Name = $"Recycler {suffix}", Recycles = true },
        };
        db.ShiftLines.Add(shiftLine);
        await db.SaveChangesAsync();
        return shiftLine.Id;
    }

    [Fact]
    public async Task The_recycle_report_lists_every_container_the_shift_filled()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "RCR1");
        var service = new RecycleShiftReportService(db);

        // A shift the recycler was not on is answered in words, not with an empty report.
        Assert.Equal("reports.noRecyclerLine", (await service.GetAsync(ids.ShiftReportId)).MessageCode);

        var line = await RecyclerLineAsync(db, ids, "RCR1");
        var first = await TestSequences.ColourAsync(db);
        var second = await TestSequences.ColourAsync(db);
        var recycler = new RecyclerService(db, new StockLedger(db, TimeProvider.System), TimeProvider.System, FactoryData.Clock);
        await recycler.AddAsync(new AddRecycledContainerRequest(line, first.Id, 100m, "Full"), ids.UserId);
        await recycler.AddAsync(new AddRecycledContainerRequest(line, first.Id, 75m, null), ids.UserId);
        await recycler.AddAsync(new AddRecycledContainerRequest(line, second.Id, 20m, null), ids.UserId);

        var report = (await service.GetAsync(ids.ShiftReportId)).Value!;

        Assert.Equal(195m, report.TotalWeight);
        Assert.Equal([100m, 75m, 20m], report.Containers.Select(c => c.Weight));
        Assert.All(report.Containers, c => Assert.StartsWith("C", c.Code));
        Assert.Equal(100m, report.Containers[0].RemainingWeight);
        Assert.Equal((first.Name, 2, 175m), (report.Colours[0].ColorName, report.Colours[0].Containers, report.Colours[0].Weight));

        using var book = new XLWorkbook(new MemoryStream(new RecycleShiftReportExcel().Build(report, TimeSpan.FromHours(3))));
        var cells = book.Worksheet(1).CellsUsed().ToList();
        Assert.All(report.Containers, c => Assert.Contains(cells, x => x.GetFormattedString() == c.Code));
        Assert.Contains(cells, x => x.HasFormula && x.Value.IsNumber && x.GetDouble() == 195d);
    }

    // ---------- the monthly report (section 19.69) ----------

    [Fact]
    public async Task A_retired_recipe_is_not_a_type_and_its_rolls_count_as_the_one_that_replaced_it()
    {
        // "Normal Black" was retired when black became a colour, but kept for the rolls made
        // to it. It was offered as a fourth type beside Normal.
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "MON2");
        var now = await RecipeAsync(db, ids, "MON2");
        var retired = await RecipeAsync(db, ids, "MON2 Black");
        await db.RecipeFamilies.Where(f => f.Id == now.RecipeFamilyId || f.Id == retired.RecipeFamilyId)
            .ExecuteUpdateAsync(u => u.SetProperty(f => f.Code, "MON2"));
        await FormedRollAsync(db, ids, now, 100m, 10, 9m);
        await FormedRollAsync(db, ids, retired, 60m, 5, 9m);
        await db.RecipeFamilies.Where(f => f.Id == retired.RecipeFamilyId)
            .ExecuteUpdateAsync(u => u.SetProperty(f => f.IsActive, false));

        var month = (await DayOfAsync(db, ids)).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        var report = (await new MonthlyReportService(db)
            .GetAsync(month, new MonthlyReportFilter(TypeId: now.RecipeFamilyId))).Value!;

        Assert.Contains(report.Types, t => t.Id == now.RecipeFamilyId);
        Assert.DoesNotContain(report.Types, t => t.Id == retired.RecipeFamilyId);
        Assert.Equal((2, 160m), (report.Sections[0].TotalCount, report.Sections[0].TotalWeight));
        Assert.Equal(15, report.Sections[1].TotalCount);
        Assert.All(report.Sections.SelectMany(s => s.Rows), r => Assert.Equal("Family MON2", r.TypeName));
    }

    [Fact]
    public async Task The_month_totals_good_production_by_general_code()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "MON1");
        var recipe = await RecipeAsync(db, ids, "MON1");

        // 100 kg of roll, formed into ten bags of 10 kg.
        await FormedRollAsync(db, ids, recipe, 100m, 10, 9m);
        // One more not weighed yet, and one scrapped: made, but no use to anybody.
        var production = new ProductionService(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var colour = await TestSequences.ColourAsync(db);
        foreach (var scrapped in new[] { false, true })
        {
            var roll = await production.LogRollAsync(
                db, new CreateRollRequest(
                    ids.ShiftLineId, recipe.Id, colour.Id, null, DateTimeOffset.UtcNow.AddMinutes(scrapped ? -9 : -5), null),
                ids.UserId);
            Assert.True(roll.IsSuccess, roll.Message);
            if (scrapped)
            {
                await db.Rolls.Where(r => r.Id == roll.Value!.Id).ExecuteUpdateAsync(u => u
                    .SetProperty(r => r.Status, RollStatus.Scrapped)
                    .SetProperty(r => r.Weight, 500m)
                    .SetProperty(r => r.RemovedAt, DateTimeOffset.UtcNow)
                    .SetProperty(r => r.RemovedByUserId, ids.UserId)
                    .SetProperty(r => r.RemovalReason, "Torn"));
            }
        }

        // One general code over two colours: one row, not two.
        await db.Rolls.Where(r => r.RecipeVersionId == recipe.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.GeneralCode, "SHMON1"));

        // Three bags on a pallet closed not full, one on a pallet still being filled, and
        // one bag defective.
        var bags = await db.ProducedBags
            .Where(x => x.ThermoProduction.Roll.RecipeVersionId == recipe.Id).OrderBy(x => x.Id).ToListAsync();
        var labels = await db.Barcodes
            .Where(x => x.ObjectType == BarcodeObjectType.Bag && bags.Select(y => y.Id).Contains(x.ObjectId))
            .ToDictionaryAsync(x => x.ObjectId, x => x.Value);
        var pallets = new PalletService(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        foreach (var load in new[] { bags.Take(3), bags.Skip(3).Take(1) })
        {
            var pallet = (await pallets.StartPalletAsync(new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId)).Value!;
            foreach (var bag in load)
            {
                var put = await pallets.ScanBagAsync(pallet.Id, new ScanBagRequest(labels[bag.Id], null), ids.UserId);
                Assert.True(put.IsSuccess, put.Message);
            }

            if (load.Count() == 3)
            {
                Assert.True((await pallets.ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId)).IsSuccess);
            }
        }

        var badId = bags[^1].Id;
        await db.ProducedBags.Where(x => x.Id == badId).ExecuteUpdateAsync(u => u
            .SetProperty(x => x.Status, ProducedBagStatus.Defective)
            .SetProperty(x => x.RemovedAt, DateTimeOffset.UtcNow)
            .SetProperty(x => x.RemovedByUserId, ids.UserId)
            .SetProperty(x => x.RemovalReason, "Torn"));

        // The database is shared by every test, so only this one's own recipe is read.
        var day = await DayOfAsync(db, ids);
        var month = day.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        var mine = new MonthlyReportFilter(TypeId: recipe.RecipeFamilyId);
        var service = new MonthlyReportService(db);
        var report = (await service.GetAsync(month, mine)).Value!;
        Assert.Equal([MonthlyKind.Roll, MonthlyKind.Bag, MonthlyKind.Pallet], report.Sections.Select(x => x.Kind));

        var rolls = Assert.Single(report.Sections[0].Rows);
        Assert.Equal(("SHMON1", 2, 100m, 1), (rolls.Code, rolls.Count, rolls.Weight, rolls.Unweighed));
        Assert.Contains(", ", rolls.ColorName);

        var made = Assert.Single(report.Sections[1].Rows);
        Assert.Equal((9, 90m), (made.Count, made.Weight));
        // Nine bags of the product's 500 plates. Rolls and pallets count no plates.
        Assert.Equal(4500, made.Plates);
        Assert.Equal(4500, report.Sections[1].TotalPlates);
        Assert.Null(rolls.Plates);
        var stacked = Assert.Single(report.Sections[2].Rows);
        Assert.Equal((1, 30m), (stacked.Count, stacked.Weight));
        // A pallet's general code is P and its bags' (section 19.26).
        Assert.Equal($"P{made.Code}", stacked.Code);

        // The filters: one kind, one colour, and a month nothing was made in.
        var onlyBags = (await service.GetAsync(month, mine with { Kind = MonthlyKind.Bag })).Value!;
        Assert.Equal(90m, Assert.Single(onlyBags.Sections).TotalWeight);
        var oneColour = (await service.GetAsync(month, mine with { ColorId = colour.Id })).Value!;
        Assert.Equal((1, 0m), (oneColour.Sections[0].TotalCount, oneColour.Sections[0].TotalWeight));
        Assert.Empty(oneColour.Sections[1].Rows);
        Assert.All((await service.GetAsync("2001-01", mine)).Value!.Sections, x => Assert.Empty(x.Rows));
        Assert.Equal("reports.badMonth", (await service.GetAsync("December", mine)).MessageCode);

        // The file says what it was filtered to, and adds up the same.
        using var book = new XLWorkbook(new MemoryStream(new MonthlyReportExcel().Build(report)));
        var cells = book.Worksheet(1).CellsUsed().ToList();
        Assert.Contains(cells, x => x.GetFormattedString() == "Family MON1");
        Assert.Contains(cells, x => x.GetFormattedString().StartsWith("Number of Plates", StringComparison.Ordinal));
        // Saved with its result, not only its formula, for a phone that does not work it out.
        Assert.Contains(cells, x => x.HasFormula && x.CachedValue.IsNumber && x.CachedValue.GetNumber() == 90d);
    }
}
