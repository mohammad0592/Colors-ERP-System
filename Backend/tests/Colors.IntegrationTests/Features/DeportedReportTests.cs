using Colors.Application.Common.Models;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Shifts;
using Colors.Domain.Entities.System;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Reports;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// The shifts there is a report of, and the mark that a report has been deported to the
/// accounting system (specification section 19.73).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class DeportedReportTests(DatabaseFixture fixture)
{
    private static DeportedReportService NewService(ColorsDbContext db, TimeProvider? clock = null) =>
        new(db, clock ?? TimeProvider.System);

    private static async Task<List<int>> ShiftsOfAsync(DeportedReportService service, ReportName report)
    {
        var result = await service.GetShiftsAsync(report);
        Assert.True(result.IsSuccess, result.Message);
        return result.Value!.Select(s => s.ShiftReportId).ToList();
    }

    private static async Task CloseAsync(ColorsDbContext db, int shiftReportId)
    {
        var shift = await db.ShiftReports.FirstAsync(r => r.Id == shiftReportId);
        shift.Status = ShiftReportStatus.Closed;
        shift.ClosedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Each_report_lists_only_the_shifts_its_own_line_worked()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DEP1");
        await CloseAsync(db, ids.ShiftReportId);

        // A second shift, on the same day but earlier, with the recycler on it alone.
        var first = await db.ShiftReports.FirstAsync(r => r.Id == ids.ShiftReportId);
        var recycler = new ProductionLine { Name = "Recycler DEP1", Recycles = true };
        var early = new Shift
        {
            Name = "Early DEP1",
            StartTime = new TimeOnly(0, 0),
            EndTime = new TimeOnly(8, 0),
        };
        db.AddRange(recycler, early);
        await db.SaveChangesAsync();
        var recyclerShift = new ShiftReport
        {
            ProductionDate = first.ProductionDate,
            ShiftId = early.Id,
            Status = ShiftReportStatus.Closed,
            OpenedByUserId = ids.UserId,
            OpenedAt = DateTimeOffset.UtcNow,
            ClosedAt = DateTimeOffset.UtcNow,
            Lines =
            [
                new ShiftLine { ProductionLineId = recycler.Id },
                // The extruder too, so the order within the day can be seen.
                new ShiftLine
                {
                    ProductionLineId = (await db.ShiftLines.FirstAsync(l => l.Id == ids.ShiftLineId)).ProductionLineId,
                },
            ],
        };
        db.ShiftReports.Add(recyclerShift);
        await db.SaveChangesAsync();

        var service = NewService(db);
        var extruder = await ShiftsOfAsync(service, ReportName.Extruder);
        // The later shift of the day comes first.
        Assert.True(extruder.IndexOf(ids.ShiftReportId) < extruder.IndexOf(recyclerShift.Id));
        Assert.Contains(ids.ShiftReportId, extruder);

        foreach (var ofTheThermo in new[] { ReportName.Thermo, ReportName.Quality })
        {
            var shifts = await ShiftsOfAsync(service, ofTheThermo);
            Assert.Contains(ids.ShiftReportId, shifts);
            Assert.DoesNotContain(recyclerShift.Id, shifts);
        }

        var recycle = await ShiftsOfAsync(service, ReportName.Recycle);
        Assert.Contains(recyclerShift.Id, recycle);
        Assert.DoesNotContain(ids.ShiftReportId, recycle);

        // And a report of a shift its line stood still on cannot be marked.
        var refused = await service.SetShiftAsync(ReportName.Recycle, ids.ShiftReportId, true, ids.UserId);
        Assert.Equal("reports.lineDidNotWork", refused.MessageCode);

        // The monthly report is of no one shift.
        Assert.Equal("reports.notOfAShift", (await service.GetShiftsAsync(ReportName.Monthly)).MessageCode);
    }

    [Fact]
    public async Task A_report_is_marked_on_its_own_and_the_mark_can_be_taken_back()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DEP2");
        await CloseAsync(db, ids.ShiftReportId);
        var service = NewService(db);

        var marked = await service.SetShiftAsync(ReportName.Extruder, ids.ShiftReportId, true, ids.UserId);
        Assert.True(marked.IsSuccess, marked.Message);
        Assert.NotNull(marked.Value!.DeportedAt);
        Assert.Equal("Test Storekeeper", marked.Value.DeportedByName);

        // The thermo's report of the same shift is a report of its own.
        var thermo = (await service.GetShiftsAsync(ReportName.Thermo)).Value!
            .Single(s => s.ShiftReportId == ids.ShiftReportId);
        Assert.Null(thermo.DeportedAt);

        // Ticked again from a screen that had not caught up: the first time stands.
        var again = await service.SetShiftAsync(ReportName.Extruder, ids.ShiftReportId, true, ids.UserId);
        Assert.Equal(marked.Value.DeportedAt, again.Value!.DeportedAt);

        var back = await service.SetShiftAsync(ReportName.Extruder, ids.ShiftReportId, false, ids.UserId);
        Assert.Null(back.Value!.DeportedAt);

        // Taking it back leaves a line behind.
        var row = await db.DeportedReports.SingleAsync(d => d.ShiftReportId == ids.ShiftReportId);
        var line = await db.AuditEntries.SingleAsync(
            e => e.ObjectType == nameof(DeportedReport) && e.ObjectId == row.Id);
        Assert.Contains("IsDeported: True → False", line.Details);
    }

    [Fact]
    public async Task A_shift_still_open_cannot_be_deported_but_a_mark_on_a_reopened_one_can_be_taken_back()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DEP3");
        var service = NewService(db);

        var open = await service.SetShiftAsync(ReportName.Thermo, ids.ShiftReportId, true, ids.UserId);
        Assert.Equal(ErrorCode.ValidationFailed, open.ErrorCode);
        Assert.Equal("reports.shiftNotClosed", open.MessageCode);

        await CloseAsync(db, ids.ShiftReportId);
        Assert.True((await service.SetShiftAsync(ReportName.Thermo, ids.ShiftReportId, true, ids.UserId)).IsSuccess);

        var shift = await db.ShiftReports.FirstAsync(r => r.Id == ids.ShiftReportId);
        shift.Status = ShiftReportStatus.Correcting;
        await db.SaveChangesAsync();

        var back = await service.SetShiftAsync(ReportName.Thermo, ids.ShiftReportId, false, ids.UserId);
        Assert.True(back.IsSuccess, back.Message);
        Assert.False(back.Value!.IsFinished);

        await CloseAsync(db, ids.ShiftReportId);
    }

    [Fact]
    public async Task Two_people_ticking_the_same_report_at_once_leave_one_mark()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DEP4");
        await CloseAsync(db, ids.ShiftReportId);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var own = fixture.CreateContext();
            return await NewService(own).SetShiftAsync(ReportName.Quality, ids.ShiftReportId, true, ids.UserId);
        }));

        Assert.All(results, r => Assert.NotNull(r.Value?.DeportedAt));
        Assert.Equal(1, await db.DeportedReports.CountAsync(d => d.ShiftReportId == ids.ShiftReportId));
    }

    [Fact]
    public async Task A_month_is_deported_once_it_is_over_and_its_shifts_are_closed()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "DEP5");
        await CloseAsync(db, ids.ShiftReportId);

        // Years ahead of every other test's shifts, so this month holds this one alone.
        var first = await db.ShiftReports.FirstAsync(r => r.Id == ids.ShiftReportId);
        var shift = new ShiftReport
        {
            ProductionDate = new DateOnly(2041, 3, 10),
            ShiftId = first.ShiftId,
            Status = ShiftReportStatus.Correcting,
            OpenedByUserId = ids.UserId,
            OpenedAt = DateTimeOffset.UtcNow,
        };
        db.ShiftReports.Add(shift);
        await db.SaveChangesAsync();

        var clock = new TestClock(new DateTimeOffset(2041, 3, 20, 8, 0, 0, TimeSpan.Zero));
        var service = NewService(db, clock);

        Assert.Equal("reports.monthNotFinished", (await service.SetMonthAsync("2041-03", true, ids.UserId)).MessageCode);
        await CloseAsync(db, shift.Id);
        // Closed, but there are days of it still to work.
        Assert.Equal("reports.monthNotFinished", (await service.SetMonthAsync("2041-03", true, ids.UserId)).MessageCode);

        clock.Now = new DateTimeOffset(2041, 4, 1, 8, 0, 0, TimeSpan.Zero);
        var marked = await service.SetMonthAsync("2041-03", true, ids.UserId);
        Assert.True(marked.IsSuccess, marked.Message);
        Assert.NotNull(marked.Value!.DeportedAt);

        var months = await service.GetMonthsAsync();
        Assert.Equal(new DateOnly(2041, 3, 1), months[0].Month);
        Assert.Equal("Test Storekeeper", months[0].DeportedByName);

        Assert.Equal("reports.monthNotWorked", (await service.SetMonthAsync("2041-04", true, ids.UserId)).MessageCode);
        Assert.Equal("reports.badMonth", (await service.SetMonthAsync("March", true, ids.UserId)).MessageCode);
    }
}
