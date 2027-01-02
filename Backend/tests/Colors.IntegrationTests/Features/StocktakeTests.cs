using Colors.Application.Features.Pallets;
using Colors.Application.Features.Production;
using Colors.Application.Features.Reports;
using Colors.Application.Features.ShiftReports;
using Colors.Application.Features.Stocktaking;
using Colors.Application.Features.Thermo;
using Colors.Domain.Entities.Barcodes;
using Colors.Domain.Entities.Production;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.Pallets;
using Colors.Infrastructure.Services.Production;
using Colors.Infrastructure.Services.Reports;
using Colors.Infrastructure.Services.ShiftReports;
using Colors.Infrastructure.Services.Stocktaking;
using Colors.Infrastructure.Services.Thermo;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// A database of its own for the stocktake (section 19.66). A stocktake counts every roll,
/// bag and pallet in the database and writes off what was not scanned — in the shared one
/// it would write off what every other test had made.
/// </summary>
[CollectionDefinition(Name)]
public sealed class StocktakeDatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "stocktake database";
}

/// <summary>
/// Counting the warehouse: scanned is there, not scanned is gone, and the differences are
/// applied together once reviewed (specification section 19.66).
/// </summary>
[Collection(StocktakeDatabaseCollection.Name)]
public class StocktakeTests(DatabaseFixture fixture)
{
    private static StocktakeService Stocktakes(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), TimeProvider.System, NullLogger<StocktakeService>.Instance);

    private static ShiftReportService Shifts(ColorsDbContext db) =>
        new(db, TimeProvider.System, NullLogger<ShiftReportService>.Instance);

    private static PalletService Pallets(ColorsDbContext db) =>
        new(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

    /// <summary>A roll made, weighed and tested: available, as the store would hold it.</summary>
    private static async Task<RollDto> AvailableRollAsync(ColorsDbContext db, FactoryData.Ids ids, RecipeFamily family)
    {
        var production = new ProductionService(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var colour = await TestSequences.ColourAsync(db);
        var roll = await production.LogRollAsync(
            db, new CreateRollRequest(ids.ShiftLineId, family.Versions[0].Id, colour.Id, ids.NormalProductId, null, null), ids.UserId);
        await production.MeasureRollAsync(roll.Value!.Id, new MeasureRollRequest(95m, 1200m), ids.UserId);
        await RollTesting.TestFullyAsync(db, roll.Value.Id, ids.UserId, false);
        return (await production.GetRollAsync(roll.Value.Id)).Value!;
    }

    private static async Task<RecipeFamily> FamilyAsync(ColorsDbContext db, FactoryData.Ids ids, string suffix)
    {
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
                },
            ],
        };
        db.RecipeFamilies.Add(family);
        await db.SaveChangesAsync();
        return family;
    }

    /// <summary>Bags, the long way: a roll formed at the thermo and its bags counted.</summary>
    private static async Task<IReadOnlyList<ProducedBagDto>> BagsAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        RecipeFamily family,
        int count)
    {
        var roll = await AvailableRollAsync(db, ids, family);
        var thermo = new ThermoService(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var run = await thermo.StartRunAsync(
            new StartThermoRunRequest(null, roll.Id, ids.ThermoShiftLineId, null, null), ids.UserId);
        Assert.True(run.IsSuccess, run.Message);
        await thermo.FinishRunAsync(run.Value!.Id, new FinishThermoRunRequest(run.Value.StartedAt.AddMinutes(45)));
        var counted = await thermo.SaveTestReportAsync(
            run.Value.Id, new SaveThermoTestRequest(count, 4m, 10m, 0m, null), ids.UserId);
        Assert.True(counted.IsSuccess, counted.Message);
        return counted.Value!.Bags;
    }

    /// <summary>A pallet with the given bags on it, closed not full.</summary>
    private static async Task<PalletDto> ClosedPalletAsync(ColorsDbContext db, FactoryData.Ids ids, IEnumerable<ProducedBagDto> bags)
    {
        var service = Pallets(db);
        var pallet = (await service.StartPalletAsync(new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId)).Value!;
        foreach (var bag in bags)
        {
            var scanned = await service.ScanBagAsync(pallet.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId);
            Assert.True(scanned.IsSuccess, scanned.Message);
        }

        var closed = await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId);
        Assert.True(closed.IsSuccess, closed.Message);
        return closed.Value!;
    }

    private static async Task CloseShiftAsync(ColorsDbContext db, FactoryData.Ids ids)
    {
        var closed = await Shifts(db).CloseAsync(ids.ShiftReportId, ids.UserId);
        Assert.True(closed.IsSuccess, closed.Message);
    }

    private static async Task<StocktakeScanDto> ScanAsync(ColorsDbContext db, int stocktakeId, string value, int userId, int? onPallet = null)
    {
        var scanned = await Stocktakes(db).ScanAsync(stocktakeId, new StocktakeScanRequest(value, onPallet), userId);
        Assert.True(scanned.IsSuccess, scanned.Message);
        return scanned.Value!;
    }

    [Fact]
    public async Task A_stocktake_is_counted_between_shifts_and_holds_the_next_one_back()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "STK1");
        var service = Stocktakes(db);

        // Not while a shift runs: the count would be wrong before it ended.
        Assert.Equal("stocktake.shiftOpen", (await service.StartAsync(new StartStocktakeRequest(), ids.UserId)).MessageCode);

        await CloseShiftAsync(db, ids);
        var started = await service.StartAsync(new StartStocktakeRequest(), ids.UserId);
        Assert.True(started.IsSuccess, started.Message);

        try
        {
            // One count at a time, and no shift opens under it.
            Assert.Equal("stocktake.alreadyCounting", (await service.StartAsync(new StartStocktakeRequest(), ids.UserId)).MessageCode);

            var shift = await db.Shifts.FirstAsync();
            var day = DateOnly.FromDateTime(DateTime.Today).AddDays(400);
            var lines = await db.ProductionLines.Select(l => l.Id).Take(1).ToListAsync();
            var opened = await Shifts(db).OpenAsync(
                new OpenShiftReportRequest(day, shift.Id, ids.UserId, lines), ids.UserId);
            Assert.Equal("shift.stocktakeCounting", opened.MessageCode);

            // A label the system does not know.
            var unknown = await ScanAsync(db, started.Value!.Id, "NOT-A-LABEL-1", ids.UserId);
            Assert.Null(unknown.Kind);
            var review = (await service.ReviewAsync(started.Value.Id)).Value!;
            Assert.Contains(review.Lines, l => l.Group == "Unknown" && l.Code == "NOT-A-LABEL-1" && !l.CanApply);
        }
        finally
        {
            Assert.True((await service.CancelAsync(started.Value!.Id, ids.UserId)).IsSuccess);
        }

        // Cancelled, nothing was changed and it is counted no more.
        Assert.Equal("stocktake.notCounting",
            (await service.ScanAsync(started.Value.Id, new StocktakeScanRequest("ANY"), ids.UserId)).MessageCode);
    }

    [Fact]
    public async Task What_was_not_scanned_is_written_off_and_what_was_found_comes_back()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "STK2");
        var family = await FamilyAsync(db, ids, "STK2");

        var here = await AvailableRollAsync(db, ids, family);
        var gone = await AvailableRollAsync(db, ids, family);
        var bags = await BagsAsync(db, ids, family, 6);
        var pallet = await ClosedPalletAsync(db, ids, bags.Take(3));
        var shipped = await ClosedPalletAsync(db, ids, bags.Skip(3).Take(1));
        Assert.True((await Pallets(db).ShipPalletAsync(new ShipPalletRequest(null, shipped.Id), ids.UserId)).IsSuccess);
        var looseHere = bags[4];
        var looseGone = bags[5];
        await CloseShiftAsync(db, ids);

        var service = Stocktakes(db);
        var stocktake = (await service.StartAsync(new StartStocktakeRequest(), ids.UserId)).Value!;
        try
        {
            await ScanAsync(db, stocktake.Id, here.RollCode, ids.UserId);
            await ScanAsync(db, stocktake.Id, pallet.Barcode, ids.UserId);
            await ScanAsync(db, stocktake.Id, looseHere.Barcode, ids.UserId);
            // Sent out in the system, standing in the warehouse.
            await ScanAsync(db, stocktake.Id, shipped.Barcode, ids.UserId);
            // Scanned twice is counted once.
            await ScanAsync(db, stocktake.Id, here.RollCode, ids.UserId);

            // Everything counted is listed, each once, with what it is to group it by.
            var counted = (await service.GetScansAsync(stocktake.Id)).Value!;
            Assert.Equal(4, counted.Count);
            var countedRoll = Assert.Single(counted, s => s.Code == here.RollCode);
            Assert.Equal("Roll", countedRoll.Kind);
            Assert.False(string.IsNullOrEmpty(countedRoll.Product));
            Assert.False(string.IsNullOrEmpty(countedRoll.Colour));
            Assert.Equal("Available", countedRoll.State);

            var review = (await service.ReviewAsync(stocktake.Id)).Value!;
            StocktakeReviewLineDto? Line(string code) => review.Lines.FirstOrDefault(l => l.Code == code);

            Assert.Equal("Missing", Line(gone.RollCode)?.Group);
            Assert.Equal("Missing", Line(looseGone.Barcode)?.Group);
            Assert.Equal("Found", Line(shipped.Barcode)?.Group);
            // Present as the system says: no line. The pallet counted whole brings its bags.
            Assert.Null(Line(here.RollCode));
            Assert.Null(Line(pallet.Barcode));
            Assert.Null(Line(looseHere.Barcode));
            Assert.All(bags.Take(3), b => Assert.Null(Line(b.Barcode)));

            // The loose bag that was not found is left out: somebody will look again.
            var applied = await service.ApplyAsync(
                stocktake.Id, new ApplyStocktakeRequest([Line(looseGone.Barcode)!.Key]), ids.UserId);
            Assert.True(applied.IsSuccess, applied.Message);
            Assert.Equal("Applied", applied.Value!.Status);
            Assert.Contains(applied.Value.Changes, c => c.Code == gone.RollCode && c.Group == "Missing");
            Assert.DoesNotContain(applied.Value.Changes, c => c.Code == looseGone.Barcode);

            // Closed, what it counted can still be read, without a status that is today's.
            var kept = (await service.GetScansAsync(stocktake.Id)).Value!;
            Assert.Equal(4, kept.Count);
            Assert.All(kept, s => Assert.Null(s.State));
            Assert.Equal("stocktake.notFound", (await service.GetScansAsync(0)).MessageCode);
        }
        finally
        {
            await service.CancelAsync(stocktake.Id, ids.UserId);
        }

        db.ChangeTracker.Clear();
        var goneRoll = await db.Rolls.SingleAsync(r => r.Id == gone.Id);
        Assert.Equal(RollStatus.WrittenOff, goneRoll.Status);
        Assert.Equal($"Not found at Stocktake {stocktake.Number}", goneRoll.RemovalReason);
        Assert.Equal(RollStatus.Available, (await db.Rolls.SingleAsync(r => r.Id == here.Id)).Status);
        Assert.Equal(ProducedBagStatus.Available, (await db.ProducedBags.SingleAsync(b => b.Id == looseGone.Id)).Status);

        var back = await db.WoodenPallets.Include(p => p.Assignments).SingleAsync(p => p.Id == shipped.Id);
        Assert.Equal(PalletStatus.ClosedNotFull, back.Status);
        Assert.Equal($"Found at Stocktake {stocktake.Number}", back.ShippingReversalReason);

        // A written-off roll cannot be measured or tested any more.
        var production = new ProductionService(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var measured = await production.MeasureRollAsync(gone.Id, new MeasureRollRequest(90m, 1000m), ids.UserId);
        Assert.Equal("roll.wasWrittenOff", measured.MessageCode);
    }

    /// <summary>
    /// Only what was chosen is counted (section 19.76). Nothing was scanned here, so anything
    /// the stocktake wrongly took as its own would be written off.
    /// </summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task What_was_not_chosen_keeps_its_stock(bool rolls, bool bagsAndPallets, bool recycle)
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, $"STKC{(rolls ? 1 : bagsAndPallets ? 2 : 3)}");
        var family = await FamilyAsync(db, ids, $"STKC{(rolls ? 1 : bagsAndPallets ? 2 : 3)}");
        var roll = await AvailableRollAsync(db, ids, family);
        var bags = await BagsAsync(db, ids, family, 2);
        var pallet = await ClosedPalletAsync(db, ids, bags.Take(1));
        var loose = bags[1];

        var colour = await TestSequences.ColourAsync(db);
        var container = new RecycledContainer
        {
            ShiftLineId = ids.ShiftLineId,
            ColorId = colour.Id,
            Weight = 12m,
            RemainingWeight = 12m,
            RecordedByUserId = ids.UserId,
            RecordedAt = DateTimeOffset.UtcNow,
        };
        db.RecycledContainers.Add(container);
        await db.SaveChangesAsync();
        var containerCode = $"C-CHOICE-{container.Id}";
        db.Barcodes.Add(new Barcode
        {
            Value = containerCode,
            ObjectType = BarcodeObjectType.Container,
            ObjectId = container.Id,
            IsActive = true,
        });
        await db.SaveChangesAsync();
        await CloseShiftAsync(db, ids);

        var service = Stocktakes(db);
        Assert.Equal("stocktake.nothingChosen",
            (await service.StartAsync(new StartStocktakeRequest(false, false, false), ids.UserId)).MessageCode);
        var stocktake = (await service.StartAsync(
            new StartStocktakeRequest(rolls, bagsAndPallets, recycle), ids.UserId)).Value!;
        try
        {
            Assert.Equal((rolls, bagsAndPallets, recycle),
                (stocktake.CountsRolls, stocktake.CountsBagsAndPallets, stocktake.CountsRecycle));

            // Scanned by mistake, it is turned away; what was chosen is taken.
            async Task TryAsync(string code, bool counted, string refusal)
            {
                var scan = await service.ScanAsync(stocktake.Id, new StocktakeScanRequest(code), ids.UserId);
                Assert.Equal(counted ? null : refusal, scan.MessageCode);
                if (counted)
                {
                    Assert.True((await service.RemoveScanAsync(stocktake.Id, scan.Value!.Id)).IsSuccess);
                }
            }

            await TryAsync(roll.RollCode, rolls, "stocktake.rollsNotCounted");
            await TryAsync(pallet.Barcode, bagsAndPallets, "stocktake.bagsNotCounted");
            await TryAsync(loose.Barcode, bagsAndPallets, "stocktake.bagsNotCounted");
            await TryAsync(containerCode, recycle, "stocktake.recycleNotCounted");
            if (!bagsAndPallets)
            {
                Assert.Equal("stocktake.bagsNotCounted", (await service.StartRecountAsync(
                    stocktake.Id, new StocktakeScanRequest(pallet.Barcode), ids.UserId)).MessageCode);
            }

            if (!recycle)
            {
                Assert.Equal("stocktake.recycleNotCounted", (await service.AddContainerAsync(
                    stocktake.Id, new StocktakeContainerRequest(colour.Id, 5m), ids.UserId)).MessageCode);
            }

            var applied = await service.ApplyAsync(stocktake.Id, new ApplyStocktakeRequest(null), ids.UserId);
            Assert.True(applied.IsSuccess, applied.Message);
            Assert.All(applied.Value!.Changes, c => Assert.True(c.Kind switch
            {
                "Roll" => rolls,
                "Bag" or "Pallet" => bagsAndPallets,
                _ => recycle,
            }));
        }
        finally
        {
            await service.CancelAsync(stocktake.Id, ids.UserId);
        }

        db.ChangeTracker.Clear();
        Assert.Equal(rolls ? RollStatus.WrittenOff : RollStatus.Available,
            (await db.Rolls.SingleAsync(r => r.Id == roll.Id)).Status);
        Assert.Equal(bagsAndPallets ? ProducedBagStatus.WrittenOff : ProducedBagStatus.Available,
            (await db.ProducedBags.SingleAsync(b => b.Id == loose.Id)).Status);
        Assert.Equal(bagsAndPallets, (await db.WoodenPallets.SingleAsync(p => p.Id == pallet.Id)).WrittenOffAt is not null);
        Assert.Equal(recycle ? 0m : 12m,
            (await db.RecycledContainers.SingleAsync(c => c.Id == container.Id)).RemainingWeight);
    }

    [Fact]
    public async Task A_recounted_pallet_holds_the_bags_counted_on_it()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "STK3");
        var family = await FamilyAsync(db, ids, "STK3");
        var bags = await BagsAsync(db, ids, family, 4);
        var pallet = await ClosedPalletAsync(db, ids, bags.Take(3));
        await CloseShiftAsync(db, ids);

        var service = Stocktakes(db);
        var stocktake = (await service.StartAsync(new StartStocktakeRequest(), ids.UserId)).Value!;
        try
        {
            var recount = await service.StartRecountAsync(stocktake.Id, new StocktakeScanRequest(pallet.Barcode), ids.UserId);
            Assert.True(recount.IsSuccess, recount.Message);
            Assert.Equal(3, recount.Value!.BagsRecorded);

            // Two of its bags are on it; the third is not; a loose bag was put on it unrecorded.
            await ScanAsync(db, stocktake.Id, bags[0].Barcode, ids.UserId, pallet.Id);
            await ScanAsync(db, stocktake.Id, bags[1].Barcode, ids.UserId, pallet.Id);
            await ScanAsync(db, stocktake.Id, bags[3].Barcode, ids.UserId, pallet.Id);

            // Only bags go on a pallet.
            var notABag = await service.ScanAsync(
                stocktake.Id, new StocktakeScanRequest(pallet.Barcode, pallet.Id), ids.UserId);
            Assert.Equal("stocktake.onlyBagsOnPallet", notABag.MessageCode);

            var review = (await service.ReviewAsync(stocktake.Id)).Value!;
            Assert.Equal("Moved", review.Lines.Single(l => l.Code == bags[3].Barcode).Group);
            Assert.Equal("Missing", review.Lines.Single(l => l.Code == bags[2].Barcode).Group);

            var applied = await service.ApplyAsync(stocktake.Id, new ApplyStocktakeRequest(null), ids.UserId);
            Assert.True(applied.IsSuccess, applied.Message);
        }
        finally
        {
            await service.CancelAsync(stocktake.Id, ids.UserId);
        }

        db.ChangeTracker.Clear();
        var counted = await db.WoodenPallets.Include(p => p.Assignments).SingleAsync(p => p.Id == pallet.Id);
        Assert.Equal(
            new[] { bags[0].Id, bags[1].Id, bags[3].Id }.Order(),
            counted.Assignments.Where(a => a.IsOnPallet).Select(a => a.ProducedBagId).Order());
        var missing = await db.ProducedBags.SingleAsync(b => b.Id == bags[2].Id);
        Assert.Equal(ProducedBagStatus.WrittenOff, missing.Status);
        Assert.Equal(ProducedBagStatus.Assigned, (await db.ProducedBags.SingleAsync(b => b.Id == bags[3].Id)).Status);
    }

    /// <summary>
    /// The report (section 19.84): one roll counted, one gone, one left unticked, one put back —
    /// and the same again after the counted one has been formed.
    /// </summary>
    [Fact]
    public async Task The_report_says_which_rolls_left_and_which_stayed_whatever_happens_after()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "STKR");
        var family = await FamilyAsync(db, ids, "STKR");
        var thermo = new ThermoService(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var counted = await AvailableRollAsync(db, ids, family);
        var gone = await AvailableRollAsync(db, ids, family);
        var left = await AvailableRollAsync(db, ids, family);
        var formed = await AvailableRollAsync(db, ids, family);
        var run = (await thermo.StartRunAsync(
            new StartThermoRunRequest(null, formed.Id, ids.ThermoShiftLineId, null, null), ids.UserId)).Value!;
        await thermo.FinishRunAsync(run.Id, new FinishThermoRunRequest(null));

        await db.ShiftReports.Where(r => r.Status != ShiftReportStatus.Closed)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, ShiftReportStatus.Closed));
        db.ChangeTracker.Clear();

        var service = Stocktakes(db);
        var started = await service.StartAsync(new StartStocktakeRequest(true, false, false), ids.UserId);
        Assert.True(started.IsSuccess, started.Message);
        var id = started.Value!.Id;
        await service.ScanAsync(id, new StocktakeScanRequest(counted.RollCode), ids.UserId);
        await service.ScanAsync(id, new StocktakeScanRequest(formed.RollCode), ids.UserId);
        var keep = (await service.ReviewAsync(id)).Value!.Lines.Single(l => l.Code == left.RollCode).Key;
        Assert.True((await service.ApplyAsync(id, new ApplyStocktakeRequest([keep]), ids.UserId)).IsSuccess);

        var reports = new StocktakeReportService(db);
        async Task<Dictionary<string, string>> ResultsAsync() =>
            (await reports.GetAsync(id, new StocktakeReportFilter())).Value!.Sections
                .SelectMany(s => s.Rolls)
                .ToDictionary(r => r.RollCode, r => r.Result);

        var first = await ResultsAsync();
        Assert.Equal("Counted", first[counted.RollCode]);
        Assert.Equal("TakenOut", first[gone.RollCode]);
        Assert.Equal("NotCounted", first[left.RollCode]);
        Assert.Equal("PutBack", first[formed.RollCode]);

        var report = (await reports.GetAsync(id, new StocktakeReportFilter())).Value!;
        Assert.Equal(report.Stayed.Rolls, report.Before.Rolls - report.TakenOut.Rolls + report.PutBack.Rolls);
        Assert.Equal(report.Stayed.Weight, report.Before.Weight - report.TakenOut.Weight + report.PutBack.Weight);

        // The next shift forms the one that was counted. The report is of the day, not of today.
        await db.ShiftReports.Where(r => r.Id == ids.ShiftReportId)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, ShiftReportStatus.Open));
        db.ChangeTracker.Clear();
        var later = await thermo.StartRunAsync(
            new StartThermoRunRequest(null, counted.Id, ids.ThermoShiftLineId, null, null), ids.UserId);
        Assert.True(later.IsSuccess, later.Message);
        Assert.Equal(first, await ResultsAsync());

        var deported = new DeportedReportService(db, TimeProvider.System);
        Assert.NotNull((await deported.SetStocktakeAsync(id, true, ids.UserId)).Value!.DeportedAt);
        Assert.Null((await deported.SetStocktakeAsync(id, false, ids.UserId)).Value!.DeportedAt);

        // Left closed, as the other tests of this database need it.
        await db.ShiftReports.Where(r => r.Id == ids.ShiftReportId)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, ShiftReportStatus.Closed));
    }
}
