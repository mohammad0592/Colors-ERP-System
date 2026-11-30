using Colors.Application.Features.Inventory;
using Colors.Application.Features.MaterialIssue;
using Colors.Domain.Constants;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.MaterialIssue;
using Colors.Infrastructure.Services.Packaging;
using Colors.Infrastructure.Services.Reports;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// Packing leaves the store on a packing ticket from Inventory Manager - P, and the line
/// only sees what it was given (specification section 19.38).
///
/// It used to be worked out from production and recorded by the thermo operator at the end
/// of the shift. Now the store issues it, takes the leftover back, and the line's Packaging
/// screen and its shift report show issued, returned and used.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class PackagingTests(DatabaseFixture fixture)
{
    private static MaterialIssueService NewTickets(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), TimeProvider.System);

    private static async Task StockUpAsync(ColorsDbContext db, int materialId, int userId, decimal quantity)
    {
        var posted = await new StockLedger(db, TimeProvider.System).PostAsync(
            materialId, MovementTypeNames.Receive, quantity, userId, "test stock");
        Assert.True(posted.IsSuccess, posted.Message);
    }

    private static async Task<decimal> BalanceAsync(ColorsDbContext db, int materialId) =>
        await db.MaterialInventory
            .Where(i => i.MaterialId == materialId)
            .Select(i => i.CurrentQuantity)
            .FirstOrDefaultAsync();

    private static CreateIssueTicketRequest Ticket(int shiftLineId, params (int Material, decimal Quantity)[] lines) =>
        new(shiftLineId, null, lines.Select(l => new IssueLineRequest(l.Material, l.Quantity)).ToList());

    [Fact]
    public async Task Packing_goes_out_on_a_ticket_from_the_packing_storekeeper()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PKG1");
        await StockUpAsync(db, ids.LargeBagsId, ids.UserId, 50);
        var tickets = NewTickets(db);

        var issued = await tickets.CreateAsync(
            Ticket(ids.ThermoShiftLineId, (ids.LargeBagsId, 20)), ids.UserId, MaterialScope.PackingOnly);

        Assert.True(issued.IsSuccess, issued.Message);
        Assert.True(issued.Value!.IsPacking);
        // Out of the store the moment it is issued, as the raw material is.
        Assert.Equal(30m, await BalanceAsync(db, ids.LargeBagsId));
    }

    [Fact]
    public async Task Each_storekeeper_issues_only_his_own_kind_and_never_both_on_one_ticket()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PKG2");
        await StockUpAsync(db, ids.LargeBagsId, ids.UserId, 50);
        await StockUpAsync(db, ids.GppsId, ids.UserId, 500);
        var tickets = NewTickets(db);

        var packingByRaw = await tickets.CreateAsync(
            Ticket(ids.ThermoShiftLineId, (ids.LargeBagsId, 5)), ids.UserId, MaterialScope.RawOnly);
        Assert.Equal("issue.packingIsP", packingByRaw.MessageCode);

        var rawByPacking = await tickets.CreateAsync(
            Ticket(ids.ShiftLineId, (ids.GppsId, 25)), ids.UserId, MaterialScope.PackingOnly);
        Assert.Equal("issue.rawIsR", rawByPacking.MessageCode);

        var mixed = await tickets.CreateAsync(
            Ticket(ids.ShiftLineId, (ids.GppsId, 25), (ids.LargeBagsId, 5)), ids.UserId);
        Assert.Equal("issue.oneKindOnly", mixed.MessageCode);

        // Nothing left the store for any of them.
        Assert.Equal(50m, await BalanceAsync(db, ids.LargeBagsId));
        Assert.Equal(500m, await BalanceAsync(db, ids.GppsId));
    }

    [Fact]
    public async Task The_line_sees_what_it_was_given_what_came_back_and_what_it_used()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PKG3");
        await StockUpAsync(db, ids.LargeBagsId, ids.UserId, 50);
        var tickets = NewTickets(db);

        var issued = await tickets.CreateAsync(
            Ticket(ids.ThermoShiftLineId, (ids.LargeBagsId, 20)), ids.UserId, MaterialScope.PackingOnly);
        var back = await tickets.RecordReturnsAsync(
            issued.Value!.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.LargeBagsId, 5)]),
            ids.UserId,
            MaterialScope.PackingOnly);
        Assert.True(back.IsSuccess, back.Message);

        // The thermo's Packaging screen: the running shift's packing line.
        var current = await new PackagingService(db).GetCurrentAsync();
        var thermo = current.Single(l => l.ShiftLineId == ids.ThermoShiftLineId);
        var bags = thermo.Materials.Single(m => m.MaterialId == ids.LargeBagsId);
        Assert.Equal(20m, bags.Issued);
        Assert.Equal(5m, bags.Returned);
        Assert.Equal(15m, bags.Used);
        Assert.Single(thermo.Tickets);

        // The thermoforming report shows the same, where the recorded packaging used to be.
        var report = (await new ThermoShiftReportService(db).GetAsync(ids.ShiftReportId)).Value!;
        Assert.True(report.PackingIssued);
        var row = report.Packaging.Single();
        Assert.Equal((20m, 5m, 15m), (row.Issued, row.Returned, row.Used));

        // And none of it reaches the raw material's waste control.
        var waste = (await new ReportsService(db).GetMaterialWasteAsync(ids.ShiftReportId)).Value!;
        Assert.DoesNotContain(waste.Lines, m => m.MaterialId == ids.LargeBagsId);
    }

    [Fact]
    public async Task The_extruder_report_shows_the_raw_material_issued_to_its_line()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PKG4");
        await StockUpAsync(db, ids.GppsId, ids.UserId, 500);

        var issued = await NewTickets(db).CreateAsync(
            Ticket(ids.ShiftLineId, (ids.GppsId, 120)), ids.UserId, MaterialScope.RawOnly);
        Assert.True(issued.IsSuccess, issued.Message);

        var report = (await new ExtruderShiftReportService(db).GetAsync(ids.ShiftReportId)).Value!;
        var gpps = Assert.Single(report.RawIssued!);
        Assert.Equal((120m, 0m, 120m), (gpps.Issued, gpps.Returned, gpps.Used));
    }

    [Fact]
    public async Task Packing_by_count_keeps_its_weight_beside_it()
    {
        // Seven plastic hoods, 2 kg: the count is required and moves the store, the weight
        // is kept beside it (section 19.39).
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PKG5");
        await StockUpAsync(db, ids.LargeBagsId, ids.UserId, 50);
        var tickets = NewTickets(db);

        var noCount = await tickets.CreateAsync(
            new CreateIssueTicketRequest(ids.ThermoShiftLineId, null,
                [new IssueLineRequest(ids.LargeBagsId, 0, Count: null, Weight: 2)]),
            ids.UserId,
            MaterialScope.PackingOnly);
        Assert.Equal("issue.countRequired", noCount.MessageCode);

        var issued = await tickets.CreateAsync(
            new CreateIssueTicketRequest(ids.ThermoShiftLineId, null,
                [new IssueLineRequest(ids.LargeBagsId, 0, Count: 7, Weight: 2)]),
            ids.UserId,
            MaterialScope.PackingOnly);
        Assert.True(issued.IsSuccess, issued.Message);
        var line = Assert.Single(issued.Value!.Lines);
        Assert.Equal((7m, 7m, 2m), (line.IssuedQuantity, line.IssuedCount!.Value, line.IssuedWeight!.Value));
        Assert.Equal(43m, await BalanceAsync(db, ids.LargeBagsId));

        var back = await tickets.RecordReturnsAsync(
            issued.Value.Id,
            new RecordReturnsRequest([new ReturnLineRequest(ids.LargeBagsId, 0, Count: 2, Weight: 0.5m)]),
            ids.UserId,
            MaterialScope.PackingOnly);
        Assert.True(back.IsSuccess, back.Message);

        var shown = (await new PackagingService(db).GetCurrentAsync())
            .Single(l => l.ShiftLineId == ids.ThermoShiftLineId)
            .Materials.Single();
        Assert.Equal((5m, 1.5m), (shown.UsedCount!.Value, shown.UsedWeight!.Value));
    }

    [Fact]
    public async Task Weighed_packing_goes_out_by_its_weight()
    {
        // The bags: their weight is required and moves the store; the count is optional.
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PKG6");
        var bags = await db.Materials.FirstAsync(m => m.Id == ids.LargeBagsId);
        bags.WeighedWhenIssued = true;
        await db.SaveChangesAsync();
        await StockUpAsync(db, ids.LargeBagsId, ids.UserId, 50);
        var tickets = NewTickets(db);

        var countOnly = await tickets.CreateAsync(
            new CreateIssueTicketRequest(ids.ThermoShiftLineId, null,
                [new IssueLineRequest(ids.LargeBagsId, 0, Count: 60, Weight: null)]),
            ids.UserId,
            MaterialScope.PackingOnly);
        Assert.Equal("issue.weightRequired", countOnly.MessageCode);

        var issued = await tickets.CreateAsync(
            new CreateIssueTicketRequest(ids.ThermoShiftLineId, null,
                [new IssueLineRequest(ids.LargeBagsId, 0, Count: 60, Weight: 5.1m)]),
            ids.UserId,
            MaterialScope.PackingOnly);
        Assert.True(issued.IsSuccess, issued.Message);
        Assert.Equal(5.1m, issued.Value!.Lines.Single().IssuedQuantity);
        Assert.Equal(44.9m, await BalanceAsync(db, ids.LargeBagsId));
    }
}
