using Colors.Application.Features.MaterialIssue;
using Colors.Application.Features.Recycler;
using Colors.Application.Features.Stocktaking;
using Colors.Domain.Constants;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Entities.Shifts;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Persistence.Seed;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.MaterialIssue;
using Colors.Infrastructure.Services.Recycler;
using Colors.Infrastructure.Services.ShiftReports;
using Colors.Infrastructure.Services.Stocktaking;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// White and black recycled material as materials of their own (specification section 19.72).
///
/// What must hold whatever is done to a container: the store's figure for each recycled
/// material is what its containers have left in them. A database of its own for each test,
/// since the rest of the suite works with one recycled material and colours of any letter.
/// </summary>
public class RecycledByColourTests : IAsyncLifetime
{
    private readonly DatabaseFixture _fixture = new();

    public Task InitializeAsync() => _fixture.InitializeAsync();

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private static StocktakeService Stocktakes(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), TimeProvider.System, NullLogger<StocktakeService>.Instance);

    private static async Task<StocktakeDto> OpenStocktakeAsync(ColorsDbContext db, Setup s)
    {
        var closed = await new ShiftReportService(db, TimeProvider.System, NullLogger<ShiftReportService>.Instance)
            .CloseAsync(s.Ids.ShiftReportId, s.Ids.UserId);
        Assert.True(closed.IsSuccess, closed.Message);
        var started = await Stocktakes(db).StartAsync(new StartStocktakeRequest(), s.Ids.UserId);
        Assert.True(started.IsSuccess, started.Message);
        return started.Value!;
    }

    private static async Task<StocktakeScanDto> ScanAsync(ColorsDbContext db, int stocktakeId, string code, int userId)
    {
        var scanned = await Stocktakes(db).ScanAsync(stocktakeId, new StocktakeScanRequest(code), userId);
        Assert.True(scanned.IsSuccess, scanned.Message);
        return scanned.Value!;
    }

    private static RecyclerService Recycler(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), TimeProvider.System, FactoryData.Clock);

    private static MaterialIssueService Issues(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), TimeProvider.System);

    private sealed record Setup(
        FactoryData.Ids Ids, int RecyclerLineId, int White, int Black, int Green, int General);

    private static async Task<Setup> SetupAsync(ColorsDbContext db)
    {
        var ids = await FactoryData.CreateAsync(db, "RBC");
        var white = new Color { Name = "White", Code = "W" };
        var black = new Color { Name = "Black", Code = "B" };
        var green = new Color { Name = "Green", Code = "G" };
        db.Colors.AddRange(white, black, green);

        var line = new ProductionLine { Name = "Recycler", Recycles = true };
        db.ProductionLines.Add(line);
        var gpps = await db.Materials.SingleAsync(m => m.Id == ids.GppsId);
        var general = new Material
        {
            Code = "MAT0002",
            Name = "Recycled Material",
            CategoryId = gpps.CategoryId,
            BaseUnitId = gpps.BaseUnitId,
            IsRecycledOutput = true,
        };
        db.Materials.Add(general);
        await db.SaveChangesAsync();

        var shiftLine = new ShiftLine { ShiftReportId = ids.ShiftReportId, ProductionLineId = line.Id };
        db.ShiftLines.Add(shiftLine);
        await db.SaveChangesAsync();

        return new Setup(ids, shiftLine.Id, white.Id, black.Id, green.Id, general.Id);
    }

    private static async Task<(int White, int Black)> OwnMaterialsAsync(ColorsDbContext db, Setup s)
    {
        var gpps = await db.Materials.AsNoTracking().SingleAsync(m => m.Id == s.Ids.GppsId);
        Material Own(string code, int colour) => new()
        {
            Code = code,
            Name = code,
            CategoryId = gpps.CategoryId,
            BaseUnitId = gpps.BaseUnitId,
            IsRecycledOutput = true,
            RecycledColorId = colour,
        };
        var (white, black) = (Own("RECYCLE W", s.White), Own("RECYCLE", s.Black));
        db.Materials.AddRange(white, black);
        await db.SaveChangesAsync();
        return (white.Id, black.Id);
    }

    private static async Task<RecycledContainerDto> FillAsync(ColorsDbContext db, Setup s, int colour, decimal weight)
    {
        var added = await Recycler(db).AddAsync(
            new AddRecycledContainerRequest(s.RecyclerLineId, colour, weight, null, 120), s.Ids.UserId);
        Assert.True(added.IsSuccess, added.Message);
        return added.Value!;
    }

    private static Task<decimal> StockAsync(ColorsDbContext db, int materialId) =>
        db.MaterialInventory.Where(i => i.MaterialId == materialId).Select(i => i.CurrentQuantity).FirstOrDefaultAsync();

    /// <summary>The balance, the ledger under it and the containers, all saying the same.</summary>
    private static async Task AssertStockAsync(ColorsDbContext db, int materialId, decimal expected)
    {
        Assert.Equal(expected, await StockAsync(db, materialId));
        Assert.Equal(expected, await db.RecycledContainers
            .Where(c => c.MaterialId == materialId).SumAsync(c => c.RemainingWeight));
        Assert.Equal(expected, await db.MaterialInventoryMovements
            .Where(m => m.MaterialId == materialId).SumAsync(m => m.Quantity * m.MovementType.Direction));
    }

    private static CreateIssueTicketRequest Take(Setup s, params (int Material, int Container, decimal Weight)[] lines) =>
        new(
            s.Ids.ShiftLineId,
            null,
            lines.Select(l => new IssueLineRequest(
                l.Material, 0m, Containers: [new ContainerDrawRequest(l.Container, l.Weight)])).ToList());

    [Fact]
    public async Task Each_colour_goes_in_and_out_as_its_own_material()
    {
        await using var db = _fixture.CreateContext();
        var s = await SetupAsync(db);
        var own = await OwnMaterialsAsync(db, s);

        var white = await FillAsync(db, s, s.White, 30m);
        var black = await FillAsync(db, s, s.Black, 20m);
        await FillAsync(db, s, s.Green, 10m);
        await AssertStockAsync(db, own.White, 30m);
        await AssertStockAsync(db, own.Black, 20m);
        await AssertStockAsync(db, s.General, 10m);

        // A black container under the white recycle is refused, naming where it goes.
        var mixedUp = await Issues(db).CreateAsync(Take(s, (own.White, black.Id, 5m)), s.Ids.UserId);
        Assert.Equal("issue.containerOtherMaterial", mixedUp.MessageCode);

        // Both on one ticket, each from its own.
        var ticket = await Issues(db).CreateAsync(
            Take(s, (own.White, white.Id, 12m), (own.Black, black.Id, 20m)), s.Ids.UserId);
        Assert.True(ticket.IsSuccess, ticket.Message);
        await AssertStockAsync(db, own.White, 18m);
        await AssertStockAsync(db, own.Black, 0m);

        // White comes back white: no need to say so, and nothing else is taken.
        var asBlack = await Issues(db).RecordReturnsAsync(
            ticket.Value!.Id, new RecordReturnsRequest([new ReturnLineRequest(own.White, 2m, ColorId: s.Black)]), s.Ids.UserId);
        Assert.Equal("issue.leftoverOwnColour", asBlack.MessageCode);
        var back = await Issues(db).RecordReturnsAsync(
            ticket.Value.Id,
            new RecordReturnsRequest([new ReturnLineRequest(own.White, 2m), new ReturnLineRequest(own.Black, 3m)]),
            s.Ids.UserId);
        Assert.True(back.IsSuccess, back.Message);
        Assert.Equal("White", back.Value!.Lines.Single(l => l.MaterialId == own.White).LeftoverInto!.Single().ColorName);
        Assert.Equal("Black", back.Value.Lines.Single(l => l.MaterialId == own.Black).LeftoverInto!.Single().ColorName);
        await AssertStockAsync(db, own.White, 20m);
        await AssertStockAsync(db, own.Black, 3m);
    }

    [Fact]
    public async Task A_colour_put_right_moves_the_weight_to_the_other_material()
    {
        await using var db = _fixture.CreateContext();
        var s = await SetupAsync(db);
        var own = await OwnMaterialsAsync(db, s);

        var container = await FillAsync(db, s, s.White, 30m);
        var ticket = await Issues(db).CreateAsync(Take(s, (own.White, container.Id, 10m)), s.Ids.UserId);

        // It was black all along, and weighed 2 kg more.
        var corrected = await Recycler(db).UpdateAsync(
            container.Id, new UpdateRecycledContainerRequest(s.Black, 32m, null), s.Ids.UserId);
        Assert.True(corrected.IsSuccess, corrected.Message);
        await AssertStockAsync(db, own.White, 0m);
        await AssertStockAsync(db, own.Black, 22m);

        // The ticket is cancelled: what it took goes back into the container, black now.
        var cancelled = await Issues(db).CancelAsync(
            ticket.Value!.Id, new CancelTicketRequest("Wrong shift"), s.Ids.UserId);
        Assert.True(cancelled.IsSuccess, cancelled.Message);
        await AssertStockAsync(db, own.White, 0m);
        await AssertStockAsync(db, own.Black, 32m);
    }

    /// <summary>
    /// The count (section 19.75): scanned as it is, weighed, not found, and found with no
    /// label. The store then says what the containers counted hold.
    /// </summary>
    [Fact]
    public async Task A_stocktake_counts_the_containers_and_the_stock_follows()
    {
        await using var db = _fixture.CreateContext();
        var s = await SetupAsync(db);
        var own = await OwnMaterialsAsync(db, s);
        var same = await FillAsync(db, s, s.White, 30m);
        var lighter = await FillAsync(db, s, s.White, 25m);
        var heavier = await FillAsync(db, s, s.Black, 20m);
        var gone = await FillAsync(db, s, s.Black, 15m);
        var leftAlone = await FillAsync(db, s, s.Green, 10m);
        var emptied = await FillAsync(db, s, s.Green, 8m);
        // 5 kg of the one that will not be found went out before, and all of the green one.
        var ticket = await Issues(db).CreateAsync(
            Take(s, (own.Black, gone.Id, 5m), (s.General, emptied.Id, 8m)), s.Ids.UserId);
        Assert.True(ticket.IsSuccess, ticket.Message);
        Assert.True((await Issues(db).CloseAsync(ticket.Value!.Id, s.Ids.UserId)).IsSuccess);

        var count = await OpenStocktakeAsync(db, s);
        var service = Stocktakes(db);
        var scanned = await ScanAsync(db, count.Id, same.Barcode!, s.Ids.UserId);
        Assert.Equal(("Container", 30m, false), (scanned.Kind, scanned.SystemWeight!.Value, scanned.IsNewContainer));
        async Task WeighAsync(string code, decimal weight)
        {
            var scan = await ScanAsync(db, count.Id, code, s.Ids.UserId);
            var weighed = await service.SetWeightAsync(count.Id, scan.Id, new StocktakeWeightRequest(weight));
            Assert.True(weighed.IsSuccess, weighed.Message);
            Assert.Equal(weight, weighed.Value!.CountedWeight);
        }

        await WeighAsync(lighter.Barcode!, 24.5m);
        // More than ever went into it: the scale on the day was wrong.
        await WeighAsync(heavier.Barcode!, 22m);
        // Empty in the system: scanned, but nobody has said what is in it.
        await ScanAsync(db, count.Id, emptied.Barcode!, s.Ids.UserId);
        var fresh = await service.AddContainerAsync(count.Id, new StocktakeContainerRequest(s.White, 12m, 120), s.Ids.UserId);
        Assert.True(fresh.IsSuccess, fresh.Message);
        Assert.True(fresh.Value!.IsNewContainer);
        Assert.StartsWith("C", fresh.Value.Code, StringComparison.Ordinal);

        // Its label prints at once; the store does not have it yet.
        await AssertStockAsync(db, own.White, 55m);
        Assert.DoesNotContain(
            (await Recycler(db).GetContainersAsync(new RecycledContainerFilter(InStoreOnly: false))).Items,
            c => c.Barcode == fresh.Value.Code);

        var review = (await service.ReviewAsync(count.Id)).Value!;
        string? Group(string code) => review.Lines.SingleOrDefault(l => l.Code == code)?.Group;
        Assert.Null(Group(same.Barcode!));
        Assert.Equal("Weighed", Group(lighter.Barcode!));
        Assert.Equal("Weighed", Group(heavier.Barcode!));
        Assert.Equal("Missing", Group(gone.Barcode!));
        Assert.Equal("Missing", Group(leftAlone.Barcode!));
        Assert.Equal("Attention", Group(emptied.Barcode!));
        Assert.Equal("Found", Group(fresh.Value.Code));
        Assert.Equal((5, 5), (review.ContainersExpected, review.ContainersScanned));
        var white = review.Recycled.Single(m => m.Code == "RECYCLE W");
        Assert.Equal((55m, 66.5m), (white.InStock, white.Counted));

        // The green one is left out: somebody will look again.
        var applied = await service.ApplyAsync(
            count.Id, new ApplyStocktakeRequest([review.Lines.Single(l => l.Code == leftAlone.Barcode).Key]), s.Ids.UserId);
        Assert.True(applied.IsSuccess, applied.Message);
        Assert.Contains(applied.Value!.Changes, c => c.Kind == "Container" && c.Code == gone.Barcode && c.Was == "10 kg");
        db.ChangeTracker.Clear();
        await AssertStockAsync(db, own.White, 66.5m);
        await AssertStockAsync(db, own.Black, 22m);
        await AssertStockAsync(db, s.General, 10m);

        // What the recycler made on its shift is what it was, whatever was counted since.
        Assert.Equal(
            108m, (await db.RecycledContainers.Where(c => c.ShiftLineId == s.RecyclerLineId).SumAsync(c => c.Weight)));
        var labelled = (await Recycler(db).GetByCodeAsync(fresh.Value.Code)).Value!;
        Assert.Equal((12m, $"Stocktake {count.Number}"), (labelled.RemainingWeight, labelled.ShiftName));

        // The one not found cannot be corrected to less than has left it.
        Assert.Equal("recycler.belowCounted", (await Recycler(db).UpdateAsync(
            gone.Id, new UpdateRecycledContainerRequest(s.Black, 14m, null), s.Ids.UserId)).MessageCode);

        // Found next time: weighed, it is back.
        var next = (await service.StartAsync(new StartStocktakeRequest(Rolls: false, BagsAndPallets: false), s.Ids.UserId)).Value!;
        var back = await ScanAsync(db, next.Id, gone.Barcode!, s.Ids.UserId);
        Assert.True((await service.SetWeightAsync(next.Id, back.Id, new StocktakeWeightRequest(10m))).IsSuccess);
        var again = (await service.ReviewAsync(next.Id)).Value!;
        var others = again.Lines.Where(l => l.Code != gone.Barcode).Select(l => l.Key).ToList();
        Assert.True((await service.ApplyAsync(next.Id, new ApplyStocktakeRequest(others), s.Ids.UserId)).IsSuccess);
        db.ChangeTracker.Clear();
        await AssertStockAsync(db, own.Black, 32m);
    }

    [Fact]
    public async Task A_container_labelled_in_a_stocktake_that_is_given_up_is_gone()
    {
        await using var db = _fixture.CreateContext();
        var s = await SetupAsync(db);
        var own = await OwnMaterialsAsync(db, s);
        var count = await OpenStocktakeAsync(db, s);
        var service = Stocktakes(db);
        async Task<StocktakeScanDto> AddAsync(decimal weight)
        {
            var added = await service.AddContainerAsync(count.Id, new StocktakeContainerRequest(s.White, weight), s.Ids.UserId);
            Assert.True(added.IsSuccess, added.Message);
            return added.Value!;
        }

        Assert.Equal("recycler.weighContainer", (await service.AddContainerAsync(
            count.Id, new StocktakeContainerRequest(s.White, 0m), s.Ids.UserId)).MessageCode);
        var undone = await AddAsync(10m);
        var kept = await AddAsync(11m);
        // Its weight typed wrong the first time; never emptied, since it is all there is to it.
        Assert.True((await service.SetWeightAsync(count.Id, kept.Id, new StocktakeWeightRequest(12m))).IsSuccess);
        Assert.Equal("recycler.weighContainer",
            (await service.SetWeightAsync(count.Id, kept.Id, new StocktakeWeightRequest(null))).MessageCode);

        Assert.True((await service.RemoveScanAsync(count.Id, undone.Id)).IsSuccess);
        Assert.Equal(12m, (await db.RecycledContainers.AsNoTracking().SingleAsync()).Weight);
        Assert.False(await db.Barcodes.AnyAsync(b => b.Value == undone.Code));

        Assert.True((await service.CancelAsync(count.Id, s.Ids.UserId)).IsSuccess);
        Assert.False(await db.RecycledContainers.AnyAsync());
        Assert.False(await db.Barcodes.AnyAsync(b => b.Value == kept.Code));
        await AssertStockAsync(db, own.White, 0m);
    }

    [Fact]
    public async Task A_database_already_in_use_is_moved_over_with_its_stock_and_formulas()
    {
        Setup s;
        int ticketId;
        await using (var db = _fixture.CreateContext())
        {
            s = await SetupAsync(db);
            var white = await FillAsync(db, s, s.White, 30m);
            await FillAsync(db, s, s.Black, 20m);
            await FillAsync(db, s, s.Green, 10m);
            // Still open as the system is updated.
            ticketId = (await Issues(db).CreateAsync(Take(s, (s.General, white.Id, 12m)), s.Ids.UserId)).Value!.Id;

            // One the factory added by hand already, with loose stock on it.
            var gpps = await db.Materials.AsNoTracking().SingleAsync(m => m.Id == s.Ids.GppsId);
            db.Materials.Add(new Material
            {
                Code = "REWORK", Name = "Typed by hand", CategoryId = gpps.CategoryId, BaseUnitId = gpps.BaseUnitId,
            });

            var family = new RecipeFamily { Name = "Normal", Code = "N", IsActive = true };
            db.RecipeFamilies.Add(family);
            await db.SaveChangesAsync();
            foreach (var colour in new[] { s.White, s.Green })
            {
                db.RollFormulas.Add(new RollFormula
                {
                    RecipeFamilyId = family.Id,
                    ColorId = colour,
                    VersionNumber = 1,
                    IsCurrent = true,
                    CreatedByUserId = s.Ids.UserId,
                    CreatedAt = DateTimeOffset.UtcNow,
                    Ingredients =
                    [
                        new RollFormulaIngredient { MaterialId = s.Ids.GppsId, Percentage = 75m, IsResin = true },
                        new RollFormulaIngredient { MaterialId = s.General, Percentage = 25m, IsResin = true },
                    ],
                });
            }

            await db.SaveChangesAsync();

            // Back to the version before, then forward as the factory's server will go.
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("SeededPeople");
            await migrator.MigrateAsync();
        }

        await using var after = _fixture.CreateContext();
        var whiteId = await after.Materials.Where(m => m.Code == "RECYCLE W").Select(m => m.Id).SingleAsync();
        var blackId = await after.Materials.Where(m => m.Code == "RECYCLE").Select(m => m.Id).SingleAsync();
        await AssertStockAsync(after, whiteId, 18m);
        await AssertStockAsync(after, blackId, 20m);
        await AssertStockAsync(after, s.General, 10m);

        Assert.Equal(6, await after.Materials.CountAsync(m =>
            new[] { "GPPS0002", "RECYCLE W", "RECYCLE", "REWORK", "ADIP2696", "ADC007" }.Contains(m.Code)));
        Assert.Equal("Typed by hand", await after.Materials.Where(m => m.Code == "REWORK").Select(m => m.Name).SingleAsync());

        // White's formula has a new version naming white recycle; green's is as it was.
        var formulas = await after.RollFormulas.Include(f => f.Ingredients).OrderBy(f => f.Id).ToListAsync();
        Assert.Equal(3, formulas.Count);
        var current = formulas.Single(f => f.ColorId == s.White && f.IsCurrent);
        Assert.Equal(2, current.VersionNumber);
        Assert.Equal(25m, current.Ingredients.Single(i => i.MaterialId == whiteId).Percentage);
        Assert.Equal(75m, current.Ingredients.Single(i => i.MaterialId == s.Ids.GppsId).Percentage);
        Assert.True(formulas.Single(f => f.ColorId == s.Green).IsCurrent);

        // The ticket from before gives its leftover, and then the rest, back to white.
        var back = await Issues(after).RecordReturnsAsync(
            ticketId, new RecordReturnsRequest([new ReturnLineRequest(s.General, 2m, ColorId: s.White)]), s.Ids.UserId);
        Assert.True(back.IsSuccess, back.Message);
        Assert.Single(back.Value!.Lines.Single().LeftoverInto!);
        await AssertStockAsync(after, whiteId, 20m);
        var cancelled = await Issues(after).CancelAsync(ticketId, new CancelTicketRequest("Wrong shift"), s.Ids.UserId);
        Assert.True(cancelled.IsSuccess, cancelled.Message);
        await AssertStockAsync(after, whiteId, 30m);
        await AssertStockAsync(after, s.General, 10m);
    }

    /// <summary>
    /// The factory had typed RECYCLE in by hand with 100 kg on it, so 19.72 left it apart from
    /// the black containers. It is joined to them now, and a stocktake counts the 100 kg (19.75).
    /// </summary>
    [Fact]
    public async Task Black_recycle_added_by_hand_with_stock_is_joined_to_its_containers()
    {
        Setup s;
        int byHand;
        await using (var db = _fixture.CreateContext())
        {
            s = await SetupAsync(db);
            await FillAsync(db, s, s.Black, 20m);
            await FillAsync(db, s, s.Green, 10m);
            var gpps = await db.Materials.AsNoTracking().SingleAsync(m => m.Id == s.Ids.GppsId);
            var recycle = new Material
            {
                Code = "RECYCLE", Name = "Typed by hand", CategoryId = gpps.CategoryId, BaseUnitId = gpps.BaseUnitId,
            };
            db.Materials.Add(recycle);
            await db.SaveChangesAsync();
            byHand = recycle.Id;
            Assert.True((await new StockLedger(db, TimeProvider.System).PostAsync(
                byHand, MovementTypeNames.Receive, 100m, s.Ids.UserId, "By hand")).IsSuccess);

            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("SeededPeople");
            await migrator.MigrateAsync("ExtruderSettings");
            Assert.False(await db.Materials.Where(m => m.Id == byHand).Select(m => m.IsRecycledOutput).SingleAsync());
            await migrator.MigrateAsync();
        }

        await using var after = _fixture.CreateContext();
        var joined = await after.Materials.SingleAsync(m => m.Id == byHand);
        Assert.True(joined.IsRecycledOutput);
        Assert.Equal(s.Black, joined.RecycledColorId);
        await AssertStockAsync(after, s.General, 10m);
        // The 20 kg in the black container, and the 100 kg in none, which Inventory shows.
        Assert.Equal(120m, await StockAsync(after, byHand));
        var shown = (await new InventoryService(
                after, new StockLedger(after, TimeProvider.System), FactoryData.Clock, NullLogger<InventoryService>.Instance)
            .GetStockAsync()).Single(m => m.MaterialId == byHand);
        Assert.Equal((120m, 20m, 1), (shown.CurrentQuantity, shown.InContainers!.Value, shown.Containers!.Value));

        var stocktakes = Stocktakes(after);
        var count = await OpenStocktakeAsync(after, s);
        foreach (var code in await after.Barcodes.Select(b => b.Value).ToListAsync())
        {
            await ScanAsync(after, count.Id, code, s.Ids.UserId);
        }

        // 95 of the 100 kg is really there, and is given a container.
        var found = await stocktakes.AddContainerAsync(
            count.Id, new StocktakeContainerRequest(s.Black, 95m, 120), s.Ids.UserId);
        Assert.True(found.IsSuccess, found.Message);
        var applied = await stocktakes.ApplyAsync(count.Id, new ApplyStocktakeRequest(null), s.Ids.UserId);
        Assert.True(applied.IsSuccess, applied.Message);
        await AssertStockAsync(after, byHand, 115m);
        await AssertStockAsync(after, s.General, 10m);
    }

    [Fact]
    public async Task A_new_database_is_seeded_with_the_same_list()
    {
        await using var db = _fixture.CreateContext();
        await using var provider = new ServiceCollection().AddLogging().AddSingleton(db).BuildServiceProvider();
        await MasterDataSeeder.SeedAsync(provider);

        var raw = await db.Materials.Where(m => m.Category.IssuedOnTickets && m.IsActive)
            .Include(m => m.RecycledColor).ToListAsync();
        string[] list =
        [
            "REWORK", "RECYCLE W", "RECYCLE", "GPPS0002", "GPPS0001", "BUTAN", "ADTALC", "ADNU1811", "ADMK901", "ADIP2696",
            "ADC007", "ADC006", "ADC005", "ADC004", "ADC003", "ADC002", "ADC001", "ADAN002", "ADAN001",
        ];
        // The factory's nineteen, and the general recycled material for every other colour.
        Assert.Equal(list.Append("MAT0002").Order(), raw.Select(m => m.Code).Order());
        Assert.All(raw.Where(m => m.Code != "MAT0002"), m => Assert.False(string.IsNullOrWhiteSpace(m.ArabicName)));
        Assert.Equal("White", raw.Single(m => m.Code == "RECYCLE W").RecycledColor!.Name);
        Assert.Equal("Black", raw.Single(m => m.Code == "RECYCLE").RecycledColor!.Name);
    }
}
