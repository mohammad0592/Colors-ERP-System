using Colors.Application.Common.Models;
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
using Colors.Infrastructure.Services.Trace;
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

    private static CreateIssueTicketRequest Take(Setup s, params (int Material, int Container)[] lines) =>
        new(
            s.Ids.ShiftLineId,
            null,
            lines.Select(l => new IssueLineRequest(
                l.Material, 0m, Containers: [new ContainerDrawRequest(l.Container)])).ToList());

    /// <summary>What is left in each container, weighed.</summary>
    private static CloseTicketRequest Left(params (int Container, decimal Weight)[] containers) =>
        new(containers.Select(c => new ContainerLeftRequest(c.Container, c.Weight)).ToList(), 120);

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
        var mixedUp = await Issues(db).CreateAsync(Take(s, (own.White, black.Id)), s.Ids.UserId);
        Assert.Equal("issue.containerOtherMaterial", mixedUp.MessageCode);

        // Both on one ticket, each from its own.
        var ticket = await Issues(db).CreateAsync(
            Take(s, (own.White, white.Id), (own.Black, black.Id)), s.Ids.UserId);
        Assert.True(ticket.IsSuccess, ticket.Message);
        await AssertStockAsync(db, own.White, 0m);
        await AssertStockAsync(db, own.Black, 0m);

        // White comes back white and black black, with nobody asked what colour it is.
        var back = await Issues(db).RecordReturnsAsync(
            ticket.Value!.Id,
            new RecordReturnsRequest(
            [
                new ReturnLineRequest(own.White, 0m, Containers: [new ContainerLeftRequest(white.Id, 2m)]),
                new ReturnLineRequest(own.Black, 0m, Containers: [new ContainerLeftRequest(black.Id, 3m)]),
            ]),
            s.Ids.UserId);
        Assert.True(back.IsSuccess, back.Message);
        Assert.Equal("White", back.Value!.Lines.Single(l => l.MaterialId == own.White).LeftoverInto!.Single().ColorName);
        Assert.Equal("Black", back.Value.Lines.Single(l => l.MaterialId == own.Black).LeftoverInto!.Single().ColorName);
        await AssertStockAsync(db, own.White, 2m);
        await AssertStockAsync(db, own.Black, 3m);
    }

    [Fact]
    public async Task A_colour_put_right_moves_the_weight_to_the_other_material()
    {
        await using var db = _fixture.CreateContext();
        var s = await SetupAsync(db);
        var own = await OwnMaterialsAsync(db, s);

        // It was black all along, and weighed 2 kg more.
        var container = await FillAsync(db, s, s.White, 30m);
        var corrected = await Recycler(db).UpdateAsync(
            container.Id, new UpdateRecycledContainerRequest(s.Black, 32m, null), s.Ids.UserId);
        Assert.True(corrected.IsSuccess, corrected.Message);
        await AssertStockAsync(db, own.White, 0m);
        await AssertStockAsync(db, own.Black, 32m);

        // Out on a ticket, nobody can say what is in it: neither put right nor issued again.
        var ticket = await Issues(db).CreateAsync(Take(s, (own.Black, container.Id)), s.Ids.UserId);
        Assert.True(ticket.IsSuccess, ticket.Message);
        Assert.Equal("recycler.outOnTicket", (await Recycler(db).UpdateAsync(
            container.Id, new UpdateRecycledContainerRequest(s.Black, 34m, null), s.Ids.UserId)).MessageCode);
        Assert.Equal("recycler.outOnTicket", (await Issues(db).CreateAsync(
            Take(s, (own.Black, container.Id)), s.Ids.UserId)).MessageCode);
        Assert.Equal(
            ticket.Value!.TicketNumber, (await Recycler(db).GetByCodeAsync(container.Barcode!)).Value!.OutOnTicket);
        await AssertStockAsync(db, own.Black, 0m);

        // Cancelled: what it took goes back into the container, under the label it has.
        var cancelled = await Issues(db).CancelAsync(
            ticket.Value.Id, new CancelTicketRequest("Wrong shift"), s.Ids.UserId);
        Assert.True(cancelled.IsSuccess, cancelled.Message);
        await AssertStockAsync(db, own.Black, 32m);
        Assert.Null((await Recycler(db).GetByCodeAsync(container.Barcode!)).Value!.OutOnTicket);
    }

    /// <summary>
    /// One container from the recycler to used up (section 19.82): out whole, back with
    /// something in it under a new label, out again, and empty. The store, the ledger and the
    /// containers say the same at every step.
    /// </summary>
    [Fact]
    public async Task A_container_goes_out_whole_and_what_is_left_gets_a_new_label()
    {
        await using var db = _fixture.CreateContext();
        var s = await SetupAsync(db);
        var own = await OwnMaterialsAsync(db, s);
        var container = await FillAsync(db, s, s.White, 30m);

        // A weight typed beside it, by an old screen or a saved draft, is not what goes out.
        var ticket = (await Issues(db).CreateAsync(
            new CreateIssueTicketRequest(
                s.Ids.ShiftLineId,
                null,
                [new IssueLineRequest(own.White, 0m, Containers: [new ContainerDrawRequest(container.Id, 12m)])]),
            s.Ids.UserId)).Value!;
        Assert.Equal(30m, ticket.Lines.Single().IssuedQuantity);
        await AssertStockAsync(db, own.White, 0m);

        // Not closed until somebody says what is left, and no more than went out.
        Assert.Equal("issue.sayWhatIsLeftIn", (await Issues(db).CloseAsync(ticket.Id, s.Ids.UserId)).MessageCode);
        Assert.Equal("issue.leftMoreThanOut", (await Issues(db).CloseAsync(
            ticket.Id, s.Ids.UserId, containers: Left((container.Id, 31m)))).MessageCode);
        db.ChangeTracker.Clear();
        await AssertStockAsync(db, own.White, 0m);

        var closed = await Issues(db).CloseAsync(ticket.Id, s.Ids.UserId, containers: Left((container.Id, 8m)));
        Assert.True(closed.IsSuccess, closed.Message);
        var line = closed.Value!.Lines.Single();
        Assert.Equal((8m, 22m), (line.ReturnedQuantity, line.NetUsed));
        var back = line.TakenFrom!.Single();
        Assert.Equal(8m, back.ReturnedWeight);
        Assert.NotEqual(container.Barcode, back.LeftoverBarcode);
        Assert.Equal("White", line.LeftoverInto!.Single().ColorName);
        await AssertStockAsync(db, own.White, 8m);

        // The old label is finished with, everywhere, and says what the new one is.
        var labels = new ProducedStockService(db, FactoryData.Clock);
        Assert.Equal("recycler.relabelled", (await Recycler(db).GetByCodeAsync(container.Barcode!)).MessageCode);
        Assert.Equal("recycler.relabelled", (await labels.GetLabelAsync(container.Barcode!)).MessageCode);
        Assert.Equal("recycler.relabelled", (await Issues(db).CreateAsync(
            Take(s, (own.White, container.Id)), s.Ids.UserId)).MessageCode);
        Assert.Equal(8m, (await labels.GetLabelAsync(back.LeftoverBarcode!)).Value!.Weight);
        var leftover = (await Recycler(db).GetByCodeAsync(back.LeftoverBarcode!)).Value!;
        Assert.Equal((8m, container.Barcode), (leftover.RemainingWeight, leftover.CameFrom));

        // The trace of the old label still tells its story, and where it went on.
        var trace = (await new TraceService(db).GetAsync(container.Barcode!)).Value!;
        Assert.Equal(back.LeftoverBarcode, trace.Container!.RelabelledAs);
        Assert.Equal((30m, 8m, back.LeftoverBarcode), (
            trace.ContainerDraws!.Single().Weight,
            trace.ContainerDraws!.Single().ReturnedWeight!.Value,
            trace.ContainerDraws!.Single().LeftoverBarcode));

        // Weighed wrong: put right on the container, and the ticket used that much less.
        var corrected = await Recycler(db).UpdateAsync(
            leftover.Id, new UpdateRecycledContainerRequest(s.White, 10m, null), s.Ids.UserId);
        Assert.True(corrected.IsSuccess, corrected.Message);
        Assert.Equal(20m, (await Issues(db).GetAsync(ticket.Id)).Value!.Lines.Single().NetUsed);
        await AssertStockAsync(db, own.White, 10m);
        Assert.Equal("recycler.leftMoreThanOut", (await Recycler(db).UpdateAsync(
            leftover.Id, new UpdateRecycledContainerRequest(s.White, 31m, null), s.Ids.UserId)).MessageCode);
        db.ChangeTracker.Clear();

        // Out again and used up: no second label, and no weight to be put right any more.
        var second = (await Issues(db).CreateAsync(Take(s, (own.White, leftover.Id)), s.Ids.UserId)).Value!;
        var used = await Issues(db).CloseAsync(second.Id, s.Ids.UserId, containers: Left((leftover.Id, 0m)));
        Assert.True(used.IsSuccess, used.Message);
        Assert.Empty(used.Value!.Lines.Single().LeftoverInto!);
        await AssertStockAsync(db, own.White, 0m);
        Assert.Equal("recycler.usedUp", (await Recycler(db).UpdateAsync(
            leftover.Id, new UpdateRecycledContainerRequest(s.White, 12m, null), s.Ids.UserId)).MessageCode);

        // What the recycler made on its shift is what it made, however often it was relabelled.
        Assert.Equal(30m, await db.RecycledContainers
            .Where(c => c.ShiftLineId == s.RecyclerLineId).SumAsync(c => c.Weight));

        // A stocktake scanning the old label is told which one to scan.
        var count = await OpenStocktakeAsync(db, s);
        Assert.Equal("recycler.relabelled", (await Stocktakes(db).ScanAsync(
            count.Id, new StocktakeScanRequest(container.Barcode!), s.Ids.UserId)).MessageCode);
    }

    /// <summary>A ticket whose leftover has gone out again was used from, and cannot be undone.</summary>
    [Fact]
    public async Task A_ticket_is_not_cancelled_once_its_leftover_has_gone_out_again()
    {
        await using var db = _fixture.CreateContext();
        var s = await SetupAsync(db);
        var own = await OwnMaterialsAsync(db, s);
        var container = await FillAsync(db, s, s.White, 30m);
        var first = (await Issues(db).CreateAsync(Take(s, (own.White, container.Id)), s.Ids.UserId)).Value!;
        var back = await Issues(db).RecordReturnsAsync(
            first.Id,
            new RecordReturnsRequest(
                [new ReturnLineRequest(own.White, 0m, Containers: [new ContainerLeftRequest(container.Id, 8m)])]),
            s.Ids.UserId);
        Assert.True(back.IsSuccess, back.Message);
        var leftover = back.Value!.Lines.Single().TakenFrom!.Single().LeftoverContainerId!.Value;

        // Weighed back once only, and then nothing is left to say when the ticket closes.
        Assert.Equal("issue.containerAlreadyBack", (await Issues(db).CloseAsync(
            first.Id, s.Ids.UserId, containers: Left((container.Id, 5m)))).MessageCode);

        var second = (await Issues(db).CreateAsync(Take(s, (own.White, leftover)), s.Ids.UserId)).Value!;
        Assert.Equal("issue.leftoverGoneOut", (await Issues(db).CancelAsync(
            first.Id, new CancelTicketRequest("Wrong shift"), s.Ids.UserId)).MessageCode);
        db.ChangeTracker.Clear();
        await AssertStockAsync(db, own.White, 0m);

        // The second undone, the first can be: all 30 kg under the label the container has now.
        Assert.True((await Issues(db).CancelAsync(
            second.Id, new CancelTicketRequest("Wrong shift"), s.Ids.UserId)).IsSuccess);
        await AssertStockAsync(db, own.White, 8m);
        var cancelled = await Issues(db).CancelAsync(first.Id, new CancelTicketRequest("Wrong shift"), s.Ids.UserId);
        Assert.True(cancelled.IsSuccess, cancelled.Message);
        await AssertStockAsync(db, own.White, 30m);
        Assert.Equal(30m, (await db.RecycledContainers.AsNoTracking().SingleAsync(c => c.Id == leftover)).RemainingWeight);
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
        // All of the second green one went out before.
        var ticket = await Issues(db).CreateAsync(Take(s, (s.General, emptied.Id)), s.Ids.UserId);
        Assert.True(ticket.IsSuccess, ticket.Message);
        Assert.True((await Issues(db).CloseAsync(
            ticket.Value!.Id, s.Ids.UserId, containers: Left((emptied.Id, 0m)))).IsSuccess);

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
        Assert.Contains(applied.Value!.Changes, c => c.Kind == "Container" && c.Code == gone.Barcode && c.Was == "15 kg");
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
        int whiteContainerId;
        await using (var db = _fixture.CreateContext())
        {
            s = await SetupAsync(db);
            var white = await FillAsync(db, s, s.White, 30m);
            whiteContainerId = white.Id;
            await FillAsync(db, s, s.Black, 20m);
            await FillAsync(db, s, s.Green, 10m);
            // Still open as the system is updated.
            ticketId = (await Issues(db).CreateAsync(Take(s, (s.General, white.Id)), s.Ids.UserId)).Value!.Id;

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
        await AssertStockAsync(after, whiteId, 0m);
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
            ticketId,
            new RecordReturnsRequest([new ReturnLineRequest(s.General, 0m, Containers: [new ContainerLeftRequest(whiteContainerId, 2m)])]),
            s.Ids.UserId);
        Assert.True(back.IsSuccess, back.Message);
        Assert.Single(back.Value!.Lines.Single().LeftoverInto!);
        await AssertStockAsync(after, whiteId, 2m);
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

    /// <summary>An issued ticket put right (sections 19.81 and 19.82): containers go on and come off it, each whole.</summary>
    [Fact]
    public async Task Putting_a_ticket_right_moves_the_weight_between_its_containers()
    {
        await using var db = _fixture.CreateContext();
        var s = await SetupAsync(db);
        var own = await OwnMaterialsAsync(db, s);
        var first = await FillAsync(db, s, s.White, 30m);
        var second = await FillAsync(db, s, s.White, 10m);
        var ticket = (await Issues(db).CreateAsync(Take(s, (own.White, first.Id)), s.Ids.UserId)).Value!;

        Task<Result<IssueTicketDto>> Edit(params int[] containers) =>
            Issues(db).EditAsync(
                ticket.Id,
                new EditTicketRequest(null, [new EditTicketLineRequest(
                    own.White, 0m, Containers: containers.Select(c => new ContainerDrawRequest(c)).ToList())]),
                s.Ids.UserId);

        // The second was forgotten.
        var more = await Edit(first.Id, second.Id);
        Assert.True(more.IsSuccess, more.Message);
        Assert.Equal(40m, more.Value!.Lines.Single().IssuedQuantity);
        await AssertStockAsync(db, own.White, 0m);

        // It was the second container all along: the first is full again.
        var other = await Edit(second.Id);
        Assert.True(other.IsSuccess, other.Message);
        Assert.Equal(second.Id, other.Value!.Lines.Single().TakenFrom!.Single().ContainerId);
        Assert.Equal(30m, (await db.RecycledContainers.AsNoTracking().SingleAsync(c => c.Id == first.Id)).RemainingWeight);
        await AssertStockAsync(db, own.White, 30m);

        // Weighed back in, it was used from: it stays on the ticket.
        Assert.True((await Issues(db).RecordReturnsAsync(
            ticket.Id,
            new RecordReturnsRequest(
                [new ReturnLineRequest(own.White, 0m, Containers: [new ContainerLeftRequest(second.Id, 4m)])]),
            s.Ids.UserId)).IsSuccess);
        Assert.Equal("issue.containerBackCannotGo", (await Edit(first.Id)).MessageCode);
        db.ChangeTracker.Clear();
        await AssertStockAsync(db, own.White, 34m);
    }
}
