using Colors.Application.Features.Inventory;
using Colors.Application.Features.MaterialIssue;
using Colors.Application.Features.Recycler;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.MaterialIssue;
using Colors.Infrastructure.Services.Recycler;
using Colors.Infrastructure.Services.Trace;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// The recycler and its containers (specification sections 11 and 19.48).
///
/// Each container is recorded as it is filled, with its colour and weight, given its own
/// code, and added to the store. It is issued by scanning it, part of it may stay, and a
/// ticket's leftover goes into a new container. The scrap going in is still not recorded —
/// it sits in two silos and is drawn out to be ground, so it is never on a scale.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class RecyclerTests(DatabaseFixture fixture)
{
    private static RecyclerService NewService(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), TimeProvider.System, FactoryData.Clock);

    /// <summary>
    /// A recycling line on this shift, plus the material its output goes into.
    ///
    /// Only one material in the database may be the recycled output, and the suite
    /// shares one, so an existing one is reused rather than a second created — which the
    /// unique index would refuse anyway.
    /// </summary>
    private static async Task<(int ShiftLineId, int MaterialId)> RecyclerLineAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        string suffix)
    {
        var line = new ProductionLine { Name = $"Recycler {suffix}", Recycles = true };
        db.ProductionLines.Add(line);
        await db.SaveChangesAsync();

        var report = await db.ShiftReports
            .Include(r => r.Lines)
            .FirstAsync(r => r.Id == ids.ShiftReportId);

        var shiftLine = new Domain.Entities.Shifts.ShiftLine { ProductionLineId = line.Id };
        report.Lines.Add(shiftLine);
        await db.SaveChangesAsync();

        var material = await db.Materials.FirstOrDefaultAsync(m => m.IsRecycledOutput);
        if (material is null)
        {
            var category = await db.MaterialCategories.FirstAsync(c => c.IssuedOnTickets);
            var unit = await db.Units.FirstAsync(u => u.Name == "Kilogram");

            material = new Material
            {
                Code = $"R{suffix}",
                Name = "Recycled Material",
                CategoryId = category.Id,
                BaseUnitId = unit.Id,
                MinQuantity = 0,
                IsRecycledOutput = true,
            };
            db.Materials.Add(material);
            await db.SaveChangesAsync();
        }

        return (shiftLine.Id, material.Id);
    }

    private static async Task<decimal> StockAsync(ColorsDbContext db, int materialId) =>
        await db.MaterialInventory
            .Where(i => i.MaterialId == materialId)
            .Select(i => i.CurrentQuantity)
            .FirstOrDefaultAsync();

    private static MaterialIssueService NewIssues(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), TimeProvider.System);

    /// <summary>A container filled on the recycler line, or the test stops there.</summary>
    private static async Task<RecycledContainerDto> FillAsync(
        RecyclerService service,
        int shiftLineId,
        int colorId,
        decimal weight,
        int userId)
    {
        var added = await service.AddAsync(
            new AddRecycledContainerRequest(shiftLineId, colorId, weight, null, 120), userId);
        Assert.True(added.IsSuccess, added.Message);
        return added.Value!;
    }

    private static async Task<decimal> RemainingAsync(ColorsDbContext db, int containerId) =>
        await db.RecycledContainers
            .AsNoTracking()
            .Where(c => c.Id == containerId)
            .Select(c => c.RemainingWeight)
            .FirstAsync();

    [Fact]
    public async Task Each_container_gets_its_own_code_and_adds_its_weight_to_the_store()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC1");
        var (shiftLineId, materialId) = await RecyclerLineAsync(db, ids, "REC1");
        var black = await TestSequences.BlackColourAsync(db);
        var other = await TestSequences.ColourAsync(db);
        var service = NewService(db);

        var before = await StockAsync(db, materialId);

        var first = await FillAsync(service, shiftLineId, black.Id, 25m, ids.UserId);
        var second = await FillAsync(service, shiftLineId, other.Id, 30.5m, ids.UserId);

        // C, the day's number, then the date and time — a code of its own each.
        Assert.StartsWith("C", first.Barcode);
        Assert.NotEqual(first.Barcode, second.Barcode);
        Assert.Equal(black.Name, first.ColorName);
        Assert.Equal(25m, first.RemainingWeight);
        Assert.False(first.IsLeftover);

        // Several containers a shift now, every kilogram of each in the store.
        Assert.Equal(before + 55.5m, await StockAsync(db, materialId));

        var draft = await service.GetDraftAsync(shiftLineId);
        Assert.True(draft.Value!.TakesContainers);
        Assert.Equal(2, draft.Value.Containers.Count);
        Assert.Contains(draft.Value.Piles, p => p.ColorId is null);

        // The label names it and says what is in it.
        var label = await new ProducedStockService(db, FactoryData.Clock).GetLabelAsync(first.Barcode!);
        Assert.True(label.IsSuccess, label.Message);
        Assert.Equal("Container", label.Value!.Kind);
        Assert.Equal(black.Name, label.Value.ColorName);
        Assert.Equal(25m, label.Value.Weight);
    }

    [Fact]
    public async Task A_container_needs_a_weight_and_a_colour()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC2");
        var (shiftLineId, materialId) = await RecyclerLineAsync(db, ids, "REC2");
        var colour = await TestSequences.ColourAsync(db);
        var service = NewService(db);
        var before = await StockAsync(db, materialId);

        var empty = await service.AddAsync(
            new AddRecycledContainerRequest(shiftLineId, colour.Id, 0m, null), ids.UserId);
        var noColour = await service.AddAsync(
            new AddRecycledContainerRequest(shiftLineId, 0, 20m, null), ids.UserId);

        Assert.Equal("recycler.weighContainer", empty.MessageCode);
        Assert.Equal("recycler.chooseColour", noColour.MessageCode);
        Assert.False(await db.RecycledContainers.AnyAsync(c => c.ShiftLineId == shiftLineId));
        Assert.Equal(before, await StockAsync(db, materialId));
    }

    [Fact]
    public async Task Containers_are_filled_only_on_a_recycling_line_of_an_open_shift()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC3");
        var (shiftLineId, _) = await RecyclerLineAsync(db, ids, "REC3");
        var colour = await TestSequences.ColourAsync(db);
        var service = NewService(db);

        // The extruder. It makes rolls; it does not grind them.
        var extruder = await service.AddAsync(
            new AddRecycledContainerRequest(ids.ShiftLineId, colour.Id, 20m, null), ids.UserId);
        Assert.Equal("recycler.lineDoesNotRecycle", extruder.MessageCode);

        var report = await db.ShiftReports.FirstAsync(r => r.Id == ids.ShiftReportId);
        report.Status = ShiftReportStatus.Closed;
        await db.SaveChangesAsync();

        var closed = await service.AddAsync(
            new AddRecycledContainerRequest(shiftLineId, colour.Id, 20m, null), ids.UserId);
        Assert.False(closed.IsSuccess);
        Assert.False((await service.GetDraftAsync(shiftLineId)).Value!.TakesContainers);
    }

    [Fact]
    public async Task Correcting_a_container_moves_the_store_by_the_difference()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC4");
        var (shiftLineId, materialId) = await RecyclerLineAsync(db, ids, "REC4");
        var first = await TestSequences.ColourAsync(db);
        var second = await TestSequences.ColourAsync(db);
        var service = NewService(db);

        var container = await FillAsync(service, shiftLineId, first.Id, 30m, ids.UserId);
        var before = await StockAsync(db, materialId);

        var corrected = await service.UpdateAsync(
            container.Id, new UpdateRecycledContainerRequest(second.Id, 26m, "Weighed again"), ids.UserId);

        Assert.True(corrected.IsSuccess, corrected.Message);
        Assert.Equal(26m, corrected.Value!.Weight);
        Assert.Equal(26m, corrected.Value.RemainingWeight);
        Assert.Equal(second.Name, corrected.Value.ColorName);
        Assert.NotNull(corrected.Value.EditedByName);
        Assert.Equal(before - 4m, await StockAsync(db, materialId));

        var unchanged = await service.UpdateAsync(
            container.Id, new UpdateRecycledContainerRequest(second.Id, 26m, "Weighed again"), ids.UserId);
        Assert.Equal("recycler.nothingChanged", unchanged.MessageCode);
    }

    [Fact]
    public async Task Issuing_takes_part_of_a_container_and_leaves_the_rest_in_it()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC5");
        var (shiftLineId, materialId) = await RecyclerLineAsync(db, ids, "REC5");
        var colour = await TestSequences.ColourAsync(db);
        var recycler = NewService(db);
        var issues = NewIssues(db);

        var container = await FillAsync(recycler, shiftLineId, colour.Id, 30m, ids.UserId);
        var before = await StockAsync(db, materialId);

        var ticket = await issues.CreateAsync(
            new CreateIssueTicketRequest(
                ids.ShiftLineId,
                null,
                [new IssueLineRequest(materialId, 0m, Containers: [new ContainerDrawRequest(container.Id, 12m)])]),
            ids.UserId);

        Assert.True(ticket.IsSuccess, ticket.Message);
        var line = ticket.Value!.Lines.Single();
        Assert.True(line.IsRecycled);
        Assert.Equal(12m, line.IssuedQuantity);
        Assert.Equal(container.Barcode, line.TakenFrom!.Single().Barcode);
        Assert.Equal(18m, await RemainingAsync(db, container.Id));
        Assert.Equal(before - 12m, await StockAsync(db, materialId));

        // No more than is in it, and its weight cannot be corrected below what went out.
        var tooMuch = await issues.CreateAsync(
            new CreateIssueTicketRequest(
                ids.ShiftLineId,
                null,
                [new IssueLineRequest(materialId, 0m, Containers: [new ContainerDrawRequest(container.Id, 20m)])]),
            ids.UserId);
        Assert.Equal("issue.containerHoldsOnly", tooMuch.MessageCode);

        var below = await recycler.UpdateAsync(
            container.Id, new UpdateRecycledContainerRequest(colour.Id, 11m, null), ids.UserId);
        Assert.Equal("recycler.belowTaken", below.MessageCode);

        // Recycled material goes only by its containers, and nothing else does.
        var typed = await issues.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(materialId, 5m)]),
            ids.UserId);
        Assert.Equal("issue.scanContainers", typed.MessageCode);

        var gpps = await issues.CreateAsync(
            new CreateIssueTicketRequest(
                ids.ShiftLineId,
                null,
                [new IssueLineRequest(ids.GppsId, 5m, Containers: [new ContainerDrawRequest(container.Id, 1m)])]),
            ids.UserId);
        Assert.Equal("issue.notFromContainers", gpps.MessageCode);
    }

    [Fact]
    public async Task A_leftover_comes_back_into_a_new_container_with_its_own_label()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC6");
        var (shiftLineId, materialId) = await RecyclerLineAsync(db, ids, "REC6");
        var colour = await TestSequences.ColourAsync(db);
        var issues = NewIssues(db);

        var container = await FillAsync(NewService(db), shiftLineId, colour.Id, 30m, ids.UserId);
        var ticket = await issues.CreateAsync(
            new CreateIssueTicketRequest(
                ids.ShiftLineId,
                null,
                [new IssueLineRequest(materialId, 0m, Containers: [new ContainerDrawRequest(container.Id, 30m)])]),
            ids.UserId);
        Assert.True(ticket.IsSuccess, ticket.Message);
        var before = await StockAsync(db, materialId);

        var noColour = await issues.RecordReturnsAsync(
            ticket.Value!.Id, new RecordReturnsRequest([new ReturnLineRequest(materialId, 5m)]), ids.UserId);
        Assert.Equal("issue.leftoverColour", noColour.MessageCode);

        var back = await issues.RecordReturnsAsync(
            ticket.Value.Id,
            new RecordReturnsRequest([new ReturnLineRequest(materialId, 5m, ColorId: colour.Id)], 120),
            ids.UserId);

        Assert.True(back.IsSuccess, back.Message);
        var leftover = back.Value!.Lines.Single().LeftoverInto!.Single();
        Assert.StartsWith("C", leftover.Barcode);
        Assert.NotEqual(container.Barcode, leftover.Barcode);
        Assert.Equal(5m, leftover.Weight);
        Assert.Equal(before + 5m, await StockAsync(db, materialId));

        // The emptied container stays empty; the leftover is a container of its own.
        Assert.Equal(0m, await RemainingAsync(db, container.Id));
        var found = await NewService(db).GetByCodeAsync(leftover.Barcode);
        Assert.True(found.Value!.IsLeftover);
        Assert.Equal(ticket.Value.TicketNumber, found.Value.TicketNumber);
    }

    [Fact]
    public async Task Cancelling_a_ticket_puts_recycled_material_back_into_its_containers()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC7");
        var (shiftLineId, materialId) = await RecyclerLineAsync(db, ids, "REC7");
        var colour = await TestSequences.ColourAsync(db);
        var recycler = NewService(db);
        var issues = NewIssues(db);

        var first = await FillAsync(recycler, shiftLineId, colour.Id, 30m, ids.UserId);
        var second = await FillAsync(recycler, shiftLineId, colour.Id, 20m, ids.UserId);

        var ticket = await issues.CreateAsync(
            new CreateIssueTicketRequest(
                ids.ShiftLineId,
                null,
                [
                    new IssueLineRequest(
                        materialId,
                        0m,
                        Containers: [new ContainerDrawRequest(first.Id, 12m), new ContainerDrawRequest(second.Id, 8m)]),
                ]),
            ids.UserId);
        Assert.True(ticket.IsSuccess, ticket.Message);

        await issues.RecordReturnsAsync(
            ticket.Value!.Id,
            new RecordReturnsRequest([new ReturnLineRequest(materialId, 5m, ColorId: colour.Id)]),
            ids.UserId);

        var cancelled = await issues.CancelAsync(
            ticket.Value.Id, new CancelTicketRequest("Issued to the wrong shift"), ids.UserId);
        Assert.True(cancelled.IsSuccess, cancelled.Message);

        // 15 kg was still out. The last container scanned is filled back first: all 8 kg to
        // the second, the other 7 to the first. The 5 kg leftover stays in its own.
        Assert.Equal(20m, await RemainingAsync(db, second.Id));
        Assert.Equal(25m, await RemainingAsync(db, first.Id));
    }

    [Fact]
    public async Task The_store_shows_recycled_material_by_colour_and_takes_none_by_hand()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC8");
        var (shiftLineId, materialId) = await RecyclerLineAsync(db, ids, "REC8");
        var colour = await TestSequences.ColourAsync(db);
        var recycler = NewService(db);

        decimal Of(RecycledStockDto stock) =>
            stock.ByColour.FirstOrDefault(c => c.ColorId == colour.Id)?.Weight ?? 0m;

        var before = Of(await recycler.GetStockAsync());
        await FillAsync(recycler, shiftLineId, colour.Id, 14m, ids.UserId);
        await FillAsync(recycler, shiftLineId, colour.Id, 6m, ids.UserId);
        Assert.Equal(before + 20m, Of(await recycler.GetStockAsync()));

        var inventory = new InventoryService(
            db, new StockLedger(db, TimeProvider.System), FactoryData.Clock, NullLogger<InventoryService>.Instance);
        var unit = await db.Materials.Where(m => m.Id == materialId).Select(m => m.BaseUnitId).FirstAsync();

        var received = await inventory.ReceiveAsync(new ReceiveMaterialRequest(materialId, unit, 50m, null), ids.UserId);
        var counted = await inventory.AdjustAsync(new AdjustStockRequest(materialId, 0m, "Counted"), ids.UserId);

        Assert.Equal("inventory.recycledFromRecycler", received.MessageCode);
        Assert.Equal("inventory.recycledByContainer", counted.MessageCode);
    }

    [Fact]
    public async Task Tracing_a_container_shows_where_it_was_filled_and_what_took_from_it()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC9");
        var (shiftLineId, materialId) = await RecyclerLineAsync(db, ids, "REC9");
        var colour = await TestSequences.ColourAsync(db);

        var container = await FillAsync(NewService(db), shiftLineId, colour.Id, 30m, ids.UserId);
        var ticket = await NewIssues(db).CreateAsync(
            new CreateIssueTicketRequest(
                ids.ShiftLineId,
                null,
                [new IssueLineRequest(materialId, 0m, Containers: [new ContainerDrawRequest(container.Id, 10m)])]),
            ids.UserId);

        var trace = await new TraceService(db).GetAsync(container.Barcode!.ToLowerInvariant());

        Assert.True(trace.IsSuccess, trace.Message);
        Assert.Equal("Container", trace.Value!.Kind);
        Assert.Equal("Recycler REC9", trace.Value.Container!.ProductionLineName);
        Assert.Equal(20m, trace.Value.Container.RemainingWeight);
        var draw = trace.Value.ContainerDraws!.Single();
        Assert.Equal(ticket.Value!.TicketNumber, draw.TicketNumber);
        Assert.Equal(10m, draw.Weight);
    }

    [Fact]
    public async Task The_database_refuses_taking_more_than_a_container_holds()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "REC10");
        var (shiftLineId, _) = await RecyclerLineAsync(db, ids, "REC10");
        var colour = await TestSequences.ColourAsync(db);

        var container = await FillAsync(NewService(db), shiftLineId, colour.Id, 10m, ids.UserId);

        // Straight to the table, past every check in the service.
        var overdraw = () => db.Database.ExecuteSqlAsync(
            $"""UPDATE "RecycledContainers" SET "RemainingWeight" = -1 WHERE "Id" = {container.Id}""");

        await Assert.ThrowsAsync<Npgsql.PostgresException>(overdraw);
    }

    [Fact]
    public async Task The_draft_asks_nothing_about_the_scrap_going_in()
    {
        // The thermo's waste is the thermo's own figure, and there is nothing to compare it
        // against: the scrap is never weighed (specification section 11).
        var fields = string.Join(
            " ",
            typeof(RecyclerDraftDto).GetProperties().Select(p => p.Name)
                .Concat(typeof(AddRecycledContainerRequest).GetProperties().Select(p => p.Name)));

        Assert.DoesNotContain("Thermo", fields, StringComparison.Ordinal);
        Assert.DoesNotContain("Scrap", fields, StringComparison.Ordinal);
    }
}
