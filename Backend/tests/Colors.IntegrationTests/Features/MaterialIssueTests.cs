using Colors.Application.Features.Inventory;
using Colors.Application.Features.MaterialIssue;
using Colors.Domain.Constants;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.MaterialIssue;
using Colors.Infrastructure.Services.ShiftReports;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colors.IntegrationTests.Features;


/// <summary>
/// Material issue and return, against a real database (specification section 7).
///
/// The subtraction these prove — issued minus returned — is the factory's whole waste
/// control. It exists because of one sentence from the owner: <i>"the workers are not
/// careful about the material."</i>
/// </summary>
[Collection(DatabaseCollection.Name)]
public class MaterialIssueTests(DatabaseFixture fixture)
{
    private static MaterialIssueService NewService(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), TimeProvider.System);

    private static async Task StockUp(ColorsDbContext db, int materialId, int userId, decimal quantity)
    {
        var ledger = new StockLedger(db, TimeProvider.System);
        var posted = await ledger.PostAsync(
            materialId, MovementTypeNames.Receive, quantity, userId, "test stock");
        Assert.True(posted.IsSuccess, posted.Message);
    }

    private static async Task<decimal> Balance(ColorsDbContext db, int materialId) =>
        await db.MaterialInventory
            .Where(i => i.MaterialId == materialId)
            .Select(i => i.CurrentQuantity)
            .FirstOrDefaultAsync();

    [Fact]
    public async Task Issuing_takes_the_material_out_of_the_store()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS1");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);

        var ticket = await NewService(db).CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, "for batch 1",
                [new IssueLineRequest(ids.GppsId, 400)]),
            ids.UserId);

        Assert.True(ticket.IsSuccess, ticket.Message);
        Assert.Equal(600, await Balance(db, ids.GppsId));
    }

    [Fact]
    public async Task A_ticket_gets_a_number_of_its_own()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS2");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        var service = NewService(db);

        var first = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 10)]),
            ids.UserId);
        var second = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 10)]),
            ids.UserId);

        Assert.NotEqual(first.Value!.TicketNumber, second.Value!.TicketNumber);
    }

    [Fact]
    public async Task A_ticket_short_of_one_material_issues_none_of_them()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS3");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        await StockUp(db, ids.TalcId, ids.UserId, 5);

        // Half a ticket issued would leave the store wrong and the worker holding
        // material nothing accounts for.
        var ticket = await NewService(db).CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null,
            [
                new IssueLineRequest(ids.GppsId, 500),
                new IssueLineRequest(ids.TalcId, 50),
            ]),
            ids.UserId);

        Assert.False(ticket.IsSuccess);
        Assert.Contains("not enough", ticket.Message!, StringComparison.OrdinalIgnoreCase);

        await using var fresh = fixture.CreateContext();
        Assert.Equal(1000, await Balance(fresh, ids.GppsId));
        Assert.Equal(5, await Balance(fresh, ids.TalcId));
        Assert.Empty(await fresh.MaterialIssueTickets.Where(t => t.ShiftLineId == ids.ShiftLineId).ToListAsync());
    }

    [Fact]
    public async Task The_leftover_comes_back_and_net_used_is_the_difference()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS4");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        var service = NewService(db);

        var ticket = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 520)]),
            ids.UserId);

        var returned = await service.RecordReturnsAsync(
            ticket.Value!.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 24.5m)]),
            ids.UserId);

        var line = returned.Value!.Lines.Single();
        Assert.Equal(520m, line.IssuedQuantity);
        Assert.Equal(24.5m, line.ReturnedQuantity);
        Assert.Equal(495.5m, line.NetUsed);

        // The leftover is back in the store, so stock is true again.
        Assert.Equal(504.5m, await Balance(db, ids.GppsId));
    }

    [Fact]
    public async Task Leftover_may_come_back_in_more_than_one_trip()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS5");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        var service = NewService(db);

        var ticket = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 100)]),
            ids.UserId);

        await service.RecordReturnsAsync(ticket.Value!.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 10)]), ids.UserId);
        var second = await service.RecordReturnsAsync(ticket.Value.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 15)]), ids.UserId);

        Assert.Equal(25m, second.Value!.Lines.Single().ReturnedQuantity);
        Assert.Equal(75m, second.Value.Lines.Single().NetUsed);
    }

    [Fact]
    public async Task More_cannot_come_back_than_went_out()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS6");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        var service = NewService(db);

        var ticket = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 100)]),
            ids.UserId);

        await service.RecordReturnsAsync(ticket.Value!.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 60)]), ids.UserId);

        // Cumulative: 60 is already back, so 50 more would be 110 out of 100 and
        // NetUsed would go negative — a number no report could explain.
        var tooMuch = await service.RecordReturnsAsync(ticket.Value.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 50)]), ids.UserId);

        Assert.False(tooMuch.IsSuccess);
        Assert.Contains("cannot return", tooMuch.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_closed_ticket_accepts_nothing_further()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS7");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        var service = NewService(db);

        var ticket = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 100)]),
            ids.UserId);

        var closed = await service.CloseAsync(ticket.Value!.Id, ids.UserId);
        Assert.True(closed.IsSuccess);
        Assert.False(closed.Value!.IsOpen);

        var late = await service.RecordReturnsAsync(ticket.Value.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 5)]), ids.UserId);

        Assert.False(late.IsSuccess);
    }

    [Fact]
    public async Task A_material_may_appear_only_once_on_a_ticket()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS8");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);

        var ticket = await NewService(db).CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null,
            [
                new IssueLineRequest(ids.GppsId, 10),
                new IssueLineRequest(ids.GppsId, 20),
            ]),
            ids.UserId);

        Assert.False(ticket.IsSuccess);
    }

    [Fact]
    public async Task Material_cannot_be_issued_to_a_closed_shift()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS9");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);

        var report = await db.ShiftReports.FirstAsync(r => r.Id == ids.ShiftReportId);
        report.Status = Domain.Enums.ShiftReportStatus.Closed;
        await db.SaveChangesAsync();

        var ticket = await NewService(db).CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 10)]),
            ids.UserId);

        Assert.False(ticket.IsSuccess);
        Assert.Contains("closed", ticket.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Every_movement_names_the_ticket_that_caused_it()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS10");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        var service = NewService(db);

        var ticket = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 100)]),
            ids.UserId);
        await service.RecordReturnsAsync(ticket.Value!.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 30)]), ids.UserId);

        // Being able to go both ways — from a stock change to its reason, and from a
        // ticket to every kilogram it moved — is the point of naming the cause.
        var moved = await db.MaterialInventoryMovements
            .Where(m => m.IssueTicketId == ticket.Value.Id)
            .Include(m => m.MovementType)
            .ToListAsync();

        Assert.Equal(2, moved.Count);
        Assert.Single(moved, m => m.MovementType.Name == MovementTypeNames.Issue);
        Assert.Single(moved, m => m.MovementType.Name == MovementTypeNames.Return);
    }

    [Fact]
    public async Task A_shift_cannot_close_while_a_ticket_is_open()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS11");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        var tickets = NewService(db);

        var ticket = await tickets.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 100)]),
            ids.UserId);

        var shifts = new ShiftReportService(db, TimeProvider.System, NullLogger<ShiftReportService>.Instance);

        // The factory's own rule. Closing first would leave the leftover with no
        // ticket to come back to, and the shift's waste figure wrong for ever.
        var tooEarly = await shifts.CloseAsync(ids.ShiftReportId, ids.UserId);
        Assert.False(tooEarly.IsSuccess);
        Assert.Contains(ticket.Value!.TicketNumber.ToString(), tooEarly.Message!, StringComparison.Ordinal);

        await tickets.CloseAsync(ticket.Value.Id, ids.UserId);

        var now = await shifts.CloseAsync(ids.ShiftReportId, ids.UserId);
        Assert.True(now.IsSuccess, now.Message);
    }

    [Fact]
    public async Task A_ticket_mixing_raw_material_and_packaging_issues_neither()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS14");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        await StockUp(db, ids.LargeBagsId, ids.UserId, 500);

        // Raw material and packing come from different storekeepers (section 19.38).
        var ticket = await NewService(db).CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null,
            [
                new IssueLineRequest(ids.GppsId, 100),
                new IssueLineRequest(ids.LargeBagsId, 20),
            ]),
            ids.UserId);

        Assert.False(ticket.IsSuccess);

        await using var fresh = fixture.CreateContext();
        Assert.Equal(1000, await Balance(fresh, ids.GppsId));
        Assert.Equal(500, await Balance(fresh, ids.LargeBagsId));
    }

    [Fact]
    public async Task The_database_refuses_a_return_larger_than_the_issue()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "ISS12");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);

        var ticket = await NewService(db).CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 100)]),
            ids.UserId);

        var line = await db.MaterialIssueTicketLines.FirstAsync(l => l.TicketId == ticket.Value!.Id);
        line.ReturnedQuantity = 200;

        // The service checks it, but so does the database — no code path can get round
        // a check constraint.
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ---------- corrections (section 19.27) ----------

    private static InventoryService NewInventory(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), FactoryData.Clock, NullLogger<InventoryService>.Instance);

    private static Task<int> LastDeliveryAsync(ColorsDbContext db, int materialId) =>
        db.MaterialInventoryMovements
            .Where(m => m.MaterialId == materialId && m.MovementType.Name == MovementTypeNames.Receive)
            .OrderByDescending(m => m.Id)
            .Select(m => m.Id)
            .FirstAsync();

    [Fact]
    public async Task A_wrong_delivery_is_taken_back_out_once()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRT1");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        await StockUp(db, ids.GppsId, ids.UserId, 250);
        var wrong = await LastDeliveryAsync(db, ids.GppsId);
        var inventory = NewInventory(db);

        var reversed = await inventory.ReverseDeliveryAsync(wrong, new ReverseDeliveryRequest("Booked twice"), ids.UserId);

        Assert.True(reversed.IsSuccess, reversed.Message);
        Assert.Equal(1000, await Balance(db, ids.GppsId));

        var twice = await inventory.ReverseDeliveryAsync(wrong, new ReverseDeliveryRequest("Booked twice"), ids.UserId);
        Assert.Equal("stock.alreadyReversed", twice.MessageCode);

        // The list shows the wrong delivery as reversed, beside what reversed it.
        var movements = (await inventory.GetMovementsAsync(new MovementFilter(ids.GppsId))).Items;
        Assert.Contains(movements, m => m.Id == wrong && m.IsReversed);
        Assert.Contains(movements, m => m.ReversesMovementId == wrong);
    }

    [Fact]
    public async Task A_delivery_already_used_cannot_be_taken_back()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRT2");
        await StockUp(db, ids.GppsId, ids.UserId, 100);
        var delivery = await LastDeliveryAsync(db, ids.GppsId);
        await NewService(db).CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 60)]), ids.UserId);

        var reversed = await NewInventory(db).ReverseDeliveryAsync(delivery, new ReverseDeliveryRequest("Wrong"), ids.UserId);

        Assert.False(reversed.IsSuccess);
        Assert.Equal(40, await Balance(db, ids.GppsId));
    }

    [Fact]
    public async Task A_ticket_issued_by_mistake_is_cancelled_and_everything_comes_back()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRT3");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        var service = NewService(db);
        var ticket = (await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 400)]),
            ids.UserId)).Value!;
        await service.RecordReturnsAsync(
            ticket.Id, new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 100)]), ids.UserId);

        var cancelled = await service.CancelAsync(ticket.Id, new CancelTicketRequest("Wrong line"), ids.UserId);

        Assert.True(cancelled.IsSuccess, cancelled.Message);
        Assert.Equal("Cancelled", cancelled.Value!.Status);
        Assert.Equal("Wrong line", cancelled.Value.CancellationReason);
        Assert.All(cancelled.Value.Lines, l => Assert.Equal(0, l.NetUsed));
        Assert.Equal(1000, await Balance(db, ids.GppsId));

        // Finished with: no more returns, and no closing it afterwards.
        var more = await service.RecordReturnsAsync(
            ticket.Id, new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 1)]), ids.UserId);
        Assert.False(more.IsSuccess);
        Assert.False((await service.CloseAsync(ticket.Id, ids.UserId)).IsSuccess);
    }

    [Fact]
    public async Task Packing_only_shows_the_packing_and_none_of_the_raw_material()
    {
        // The thermo operator's view of the store (section 19.32): the bags and wooden
        // pallets he packs with, and nothing that goes into the extruder's mixer.
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PACK1");
        await StockUp(db, ids.GppsId, ids.UserId, 50);
        await StockUp(db, ids.LargeBagsId, ids.UserId, 20);
        var inventory = NewInventory(db);

        var stock = await inventory.GetStockAsync(scope: MaterialScope.PackingOnly);
        Assert.Contains(stock, row => row.MaterialId == ids.LargeBagsId);
        Assert.DoesNotContain(stock, row => row.MaterialId == ids.GppsId);
        Assert.All(stock, row => Assert.False(row.IssuedOnTickets));

        var moves = await Pages.AllAsync(page =>
            inventory.GetMovementsAsync(new MovementFilter(Scope: MaterialScope.PackingOnly), page));
        Assert.Contains(moves, move => move.MaterialId == ids.LargeBagsId);
        Assert.DoesNotContain(moves, move => move.MaterialId == ids.GppsId);

        // Everyone else still sees both.
        var everything = await inventory.GetStockAsync();
        Assert.Contains(everything, row => row.MaterialId == ids.GppsId);
    }

    [Fact]
    public async Task Each_storekeeper_receives_his_own_kind_of_material()
    {
        // Inventory Manager - R the raw material, Inventory Manager - P everything else, and
        // one holding both, or the administrator, either (section 19.37).
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "INV2");
        var inventory = NewInventory(db);

        var gpps = await db.Materials.FirstAsync(m => m.Id == ids.GppsId);
        var bags = await db.Materials.FirstAsync(m => m.Id == ids.LargeBagsId);

        var rawByPacker = await inventory.ReceiveAsync(
            new ReceiveMaterialRequest(gpps.Id, gpps.BaseUnitId, 10, null), ids.UserId, MaterialScope.PackingOnly);
        Assert.Equal("inventory.receivePackingOnly", rawByPacker.MessageCode);

        var bagsByRawKeeper = await inventory.ReceiveAsync(
            new ReceiveMaterialRequest(bags.Id, bags.BaseUnitId, 10, null), ids.UserId, MaterialScope.RawOnly);
        Assert.Equal("inventory.receiveRawOnly", bagsByRawKeeper.MessageCode);

        Assert.True((await inventory.ReceiveAsync(
            new ReceiveMaterialRequest(gpps.Id, gpps.BaseUnitId, 10, null), ids.UserId, MaterialScope.RawOnly)).IsSuccess);
        Assert.True((await inventory.ReceiveAsync(
            new ReceiveMaterialRequest(bags.Id, bags.BaseUnitId, 10, null), ids.UserId, MaterialScope.PackingOnly)).IsSuccess);
        Assert.True((await inventory.ReceiveAsync(
            new ReceiveMaterialRequest(bags.Id, bags.BaseUnitId, 10, null), ids.UserId, MaterialScope.All)).IsSuccess);

        // And each sees only his own kind in the store.
        var raw = await inventory.GetStockAsync(scope: MaterialScope.RawOnly);
        Assert.Contains(raw, row => row.MaterialId == gpps.Id);
        Assert.DoesNotContain(raw, row => row.MaterialId == bags.Id);
    }

    // ---------- a ticket started empty, filled, then issued (section 19.53) ----------

    [Fact]
    public async Task A_started_ticket_is_numbered_and_takes_nothing_until_it_is_issued()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DRF1");
        await StockUp(db, ids.GppsId, ids.UserId, 500m);
        var service = NewService(db);

        var started = await service.StartAsync(new StartIssueTicketRequest(ids.ShiftLineId, IsPacking: false), ids.UserId);
        Assert.True(started.IsSuccess, started.Message);
        Assert.True(started.Value!.IsDraft);
        Assert.Equal("Draft", started.Value.Status);
        Assert.True(started.Value.TicketNumber > 0);
        Assert.Empty(started.Value.Lines);

        // Typed and kept, the store untouched.
        var saved = await service.SaveDraftAsync(
            started.Value.Id, new SaveIssueDraftRequest("Mix 1", [new IssueLineRequest(ids.GppsId, 120m)]));
        Assert.True(saved.IsSuccess, saved.Message);
        Assert.Equal(120m, saved.Value!.DraftLines!.Single().Quantity);
        Assert.Equal(500m, await Balance(db, ids.GppsId));

        // Packing has no place on a raw ticket.
        var packing = await service.SaveDraftAsync(
            started.Value.Id, new SaveIssueDraftRequest(null, [new IssueLineRequest(ids.LargeBagsId, 0m, Weight: 2m)]));
        Assert.Equal("issue.draftIsRaw", packing.MessageCode);

        // Issued: the ticket keeps its number, and the material leaves the store.
        var issued = await service.IssueDraftAsync(
            started.Value.Id, new SaveIssueDraftRequest("Mix 1", [new IssueLineRequest(ids.GppsId, 120m)]), ids.UserId);
        Assert.True(issued.IsSuccess, issued.Message);
        Assert.False(issued.Value!.IsDraft);
        Assert.True(issued.Value.IsOpen);
        Assert.Equal(started.Value.TicketNumber, issued.Value.TicketNumber);
        Assert.Equal(120m, issued.Value.Lines.Single().IssuedQuantity);
        Assert.Empty(issued.Value.DraftLines!);
        Assert.Equal(380m, await Balance(db, ids.GppsId));

        var again = await service.IssueDraftAsync(
            started.Value.Id, new SaveIssueDraftRequest(null, [new IssueLineRequest(ids.GppsId, 1m)]), ids.UserId);
        Assert.Equal("issue.alreadyIssued", again.MessageCode);
    }

    [Fact]
    public async Task A_draft_is_issued_only_when_the_store_holds_it_and_can_be_deleted()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DRF2");
        await StockUp(db, ids.TalcId, ids.UserId, 10m);
        var service = NewService(db);

        var draft = (await service.StartAsync(new StartIssueTicketRequest(ids.ShiftLineId, IsPacking: false), ids.UserId)).Value!;

        // The same checks as issuing in one go: the store cannot give what it does not hold.
        var tooMuch = await service.IssueDraftAsync(
            draft.Id, new SaveIssueDraftRequest(null, [new IssueLineRequest(ids.TalcId, 50m)]), ids.UserId);
        Assert.False(tooMuch.IsSuccess);
        Assert.Equal(10m, await Balance(db, ids.TalcId));

        var empty = await service.IssueDraftAsync(draft.Id, new SaveIssueDraftRequest(null, []), ids.UserId);
        Assert.Equal("issue.needsAMaterial", empty.MessageCode);

        Assert.True((await service.DeleteDraftAsync(draft.Id)).IsSuccess);
        Assert.False(await db.MaterialIssueTickets.AnyAsync(t => t.Id == draft.Id));

        // Only a draft is deleted: an issued ticket is cancelled, with a reason.
        var issued = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.TalcId, 1m)]), ids.UserId);
        Assert.Equal("issue.alreadyIssued", (await service.DeleteDraftAsync(issued.Value!.Id)).MessageCode);
    }

    [Fact]
    public async Task An_unfilled_draft_does_not_hold_the_shift_open_and_goes_with_it()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DRF3");
        var service = NewService(db);

        var draft = (await service.StartAsync(new StartIssueTicketRequest(ids.ShiftLineId, IsPacking: false), ids.UserId)).Value!;

        // A packing ticket for a line that takes no raw material is fine; raw for it is not.
        var rawOnThermo = await service.StartAsync(
            new StartIssueTicketRequest(ids.ThermoShiftLineId, IsPacking: false), ids.UserId);
        Assert.Equal("issue.lineTakesNoRaw", rawOnThermo.MessageCode);

        var shifts = new ShiftReportService(db, TimeProvider.System, NullLogger<ShiftReportService>.Instance);
        var closed = await shifts.CloseAsync(ids.ShiftReportId, ids.UserId);

        Assert.True(closed.IsSuccess, closed.Message);
        Assert.False(await db.MaterialIssueTickets.AnyAsync(t => t.Id == draft.Id));
    }

    [Fact]
    public async Task A_ticket_starts_with_the_materials_picked_and_keeps_them_until_issued()
    {
        // The store keeps far more than a shift takes; the storekeeper picks what is going out
        // as he starts the ticket, and only those are on it (section 19.59).
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DRF4");
        await StockUp(db, ids.GppsId, ids.UserId, 500m);
        await StockUp(db, ids.TalcId, ids.UserId, 50m);
        var service = NewService(db);

        // Only the ticket's own kind: bags have no place on a raw ticket.
        var wrongKind = await service.StartAsync(
            new StartIssueTicketRequest(ids.ShiftLineId, IsPacking: false, MaterialIds: [ids.GppsId, ids.LargeBagsId]), ids.UserId);
        Assert.Equal("issue.draftIsRaw", wrongKind.MessageCode);

        var started = await service.StartAsync(
            new StartIssueTicketRequest(ids.ShiftLineId, IsPacking: false, MaterialIds: [ids.GppsId, ids.TalcId, ids.GppsId]), ids.UserId);
        Assert.True(started.IsSuccess, started.Message);
        Assert.Equal(
            new[] { ids.GppsId, ids.TalcId }.Order(),
            started.Value!.DraftLines!.Select(l => l.MaterialId).Order());
        Assert.All(started.Value.DraftLines!, l => Assert.Equal(0m, l.Quantity));

        // Saved with only one weighed: the other stays on the draft, still to be filled.
        var saved = await service.SaveDraftAsync(
            started.Value.Id,
            new SaveIssueDraftRequest(null, [new IssueLineRequest(ids.GppsId, 120m), new IssueLineRequest(ids.TalcId, 0m)]));
        Assert.True(saved.IsSuccess, saved.Message);
        Assert.Equal(2, saved.Value!.DraftLines!.Count);

        // Issued: only what has a figure goes out.
        var issued = await service.IssueDraftAsync(
            started.Value.Id,
            new SaveIssueDraftRequest(null, [new IssueLineRequest(ids.GppsId, 120m), new IssueLineRequest(ids.TalcId, 0m)]),
            ids.UserId);
        Assert.True(issued.IsSuccess, issued.Message);
        Assert.Equal(ids.GppsId, issued.Value!.Lines.Single().MaterialId);
        Assert.Equal(50m, await Balance(db, ids.TalcId));
    }

    // ---------- the line operators issue to their own line (section 19.60) ----------

    [Fact]
    public async Task The_thermo_operator_issues_packing_to_his_own_line_only()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "OPI1");
        await StockUp(db, ids.LargeBagsId, ids.UserId, 500m);
        var service = NewService(db);

        // He is set on the thermo line; nobody is on the extruder.
        var thermo = await db.ShiftLines.SingleAsync(l => l.Id == ids.ThermoShiftLineId);
        thermo.OperatorUserId = ids.UserId;
        await db.SaveChangesAsync();
        var thermoOperator = new IssueScope(MaterialScope.PackingOnly, ids.UserId);

        var packing = await service.StartAsync(
            new StartIssueTicketRequest(ids.ThermoShiftLineId, IsPacking: true, MaterialIds: [ids.LargeBagsId]), ids.UserId, thermoOperator);
        Assert.True(packing.IsSuccess, packing.Message);

        // Not the extruder, and not raw material.
        var extruder = await service.StartAsync(
            new StartIssueTicketRequest(ids.ShiftLineId, IsPacking: true), ids.UserId, thermoOperator);
        Assert.Equal("issue.notYourLine", extruder.MessageCode);
        var raw = await service.StartAsync(
            new StartIssueTicketRequest(ids.ShiftLineId, IsPacking: false), ids.UserId, thermoOperator);
        Assert.Equal("issue.operatorPackingOnly", raw.MessageCode);

        // Issued in one go to his line, it is his to count back and close.
        var issued = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ThermoShiftLineId, null, [new IssueLineRequest(ids.LargeBagsId, 0m, Count: 20m)]),
            ids.UserId,
            thermoOperator);
        Assert.True(issued.IsSuccess, issued.Message);

        // Moved to the extruder, the thermo's tickets are no longer his. Written straight to
        // the table: issuing has let go of what this context was tracking.
        await db.ShiftLines.Where(l => l.Id == ids.ThermoShiftLineId)
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.OperatorUserId, (int?)null));
        await db.ShiftLines.Where(l => l.Id == ids.ShiftLineId)
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.OperatorUserId, ids.UserId));
        db.ChangeTracker.Clear();

        var closed = await service.CloseAsync(issued.Value!.Id, ids.UserId, thermoOperator);
        Assert.Equal("issue.notYourLine", closed.MessageCode);
        var seen = await service.GetAllAsync(ids.ShiftReportId, scope: thermoOperator);
        Assert.DoesNotContain(seen.Items, t => t.Id == issued.Value.Id);
    }

    [Fact]
    public async Task The_extruder_operator_issues_raw_material_and_packing_to_the_extruder_only()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "OPI2");
        await StockUp(db, ids.GppsId, ids.UserId, 500m);
        var service = NewService(db);

        var extruder = await db.ShiftLines.SingleAsync(l => l.Id == ids.ShiftLineId);
        extruder.OperatorUserId = ids.UserId;
        await db.SaveChangesAsync();
        var extruderOperator = new IssueScope(MaterialScope.All, ids.UserId);

        var raw = await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 50m)]),
            ids.UserId,
            extruderOperator);
        Assert.True(raw.IsSuccess, raw.Message);
        var packing = await service.StartAsync(
            new StartIssueTicketRequest(ids.ShiftLineId, IsPacking: true), ids.UserId, extruderOperator);
        Assert.True(packing.IsSuccess, packing.Message);

        // The thermo is not his line.
        var thermo = await service.StartAsync(
            new StartIssueTicketRequest(ids.ThermoShiftLineId, IsPacking: true), ids.UserId, extruderOperator);
        Assert.Equal("issue.notYourLine", thermo.MessageCode);

        // A storekeeper issues to any line, as before.
        var storekeeper = await service.StartAsync(
            new StartIssueTicketRequest(ids.ThermoShiftLineId, IsPacking: true), ids.UserId, MaterialScope.PackingOnly);
        Assert.True(storekeeper.IsSuccess, storekeeper.Message);

        // His list is his own line's tickets.
        var seen = await service.GetAllAsync(ids.ShiftReportId, scope: extruderOperator);
        Assert.Equal(2, seen.Items.Count);
        Assert.DoesNotContain(seen.Items, t => t.Id == storekeeper.Value!.Id);
    }

    [Fact]
    public async Task An_issued_ticket_is_put_right_and_the_store_moves_by_the_difference()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "EDT1");
        await StockUp(db, ids.GppsId, ids.UserId, 1000);
        await StockUp(db, ids.TalcId, ids.UserId, 50);
        var service = NewService(db);
        var ticket = (await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null,
                [new IssueLineRequest(ids.GppsId, 400), new IssueLineRequest(ids.TalcId, 20)]),
            ids.UserId)).Value!;
        await service.RecordReturnsAsync(
            ticket.Id, new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 100)]), ids.UserId);

        // 440 went out, not 400. What came back was not said, so it stays as it was.
        var edited = await service.EditAsync(
            ticket.Id,
            new EditTicketRequest("second mix", [new EditTicketLineRequest(ids.GppsId, 440)]),
            ids.UserId);

        Assert.True(edited.IsSuccess, edited.Message);
        var line = edited.Value!.Lines.Single(l => l.MaterialId == ids.GppsId);
        Assert.Equal((440m, 100m, 340m), (line.IssuedQuantity, line.ReturnedQuantity, line.NetUsed));
        Assert.Equal(20m, edited.Value.Lines.Single(l => l.MaterialId == ids.TalcId).IssuedQuantity);
        Assert.Equal("second mix", edited.Value.Notes);
        Assert.NotNull(edited.Value.EditedByName);
        Assert.Equal(660m, await Balance(db, ids.GppsId));
        Assert.Equal(30m, await Balance(db, ids.TalcId));

        // And 10 came back, not 100.
        await service.EditAsync(
            ticket.Id,
            new EditTicketRequest(null,
                [new EditTicketLineRequest(ids.GppsId, 440, Back: new TicketBackRequest(10))]),
            ids.UserId);
        Assert.Equal(570m, await Balance(db, ids.GppsId));

        // The ledger still adds up to the balance, and says which ticket moved it.
        var movements = await db.MaterialInventoryMovements
            .Include(m => m.MovementType)
            .Where(m => m.MaterialId == ids.GppsId)
            .ToListAsync();
        Assert.Equal(570m, movements.Sum(m => m.Quantity * m.MovementType.Direction));
        Assert.Equal(2, movements.Count(m => m.IssueTicketId == ticket.Id && m.Notes!.Contains("corrected")));
    }

    [Fact]
    public async Task A_ticket_is_not_put_right_beyond_the_store_below_what_came_back_or_once_closed()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "EDT2");
        await StockUp(db, ids.GppsId, ids.UserId, 500);
        var service = NewService(db);
        var ticket = (await service.CreateAsync(
            new CreateIssueTicketRequest(ids.ShiftLineId, null, [new IssueLineRequest(ids.GppsId, 400)]),
            ids.UserId)).Value!;
        await service.RecordReturnsAsync(
            ticket.Id, new RecordReturnsRequest([new ReturnLineRequest(ids.GppsId, 50)]), ids.UserId);

        Task<Colors.Application.Common.Models.Result<IssueTicketDto>> Edit(int material, decimal quantity) =>
            service.EditAsync(
                ticket.Id, new EditTicketRequest(null, [new EditTicketLineRequest(material, quantity)]), ids.UserId);

        // The store holds 150 more, not 200.
        var tooMuch = await Edit(ids.GppsId, 600);
        Assert.Contains("not enough", tooMuch.Message!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("issue.backAboveOut", (await Edit(ids.GppsId, 40)).MessageCode);
        Assert.Equal("issue.lineNeedsWeight", (await Edit(ids.GppsId, 0)).MessageCode);
        Assert.Equal("issue.notOnTicket", (await Edit(ids.TalcId, 5)).MessageCode);

        await using (var fresh = fixture.CreateContext())
        {
            Assert.Equal(150m, await Balance(fresh, ids.GppsId));
            Assert.Equal(400m, (await fresh.MaterialIssueTicketLines.SingleAsync(l => l.TicketId == ticket.Id)).IssuedQuantity);
        }

        await service.CloseAsync(ticket.Id, ids.UserId);
        Assert.Equal("issue.ticketClosed", (await Edit(ids.GppsId, 390)).MessageCode);
    }
}
