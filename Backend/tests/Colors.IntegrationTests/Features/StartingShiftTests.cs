using Colors.Application.Features.Production;
using Colors.Application.Features.ShiftReports;
using Colors.Domain.Common;
using Colors.Domain.Entities.Production;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Production;
using Colors.Infrastructure.Services.ShiftReports;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// The roll numbers start again at 01 when a shift is opened as the extruder's starting
/// shift, and at no other time (specification section 19.16).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class StartingShiftTests(DatabaseFixture fixture)
{
    private static ShiftReportService Shifts(ColorsDbContext db) =>
        new(db, TimeProvider.System, NullLogger<ShiftReportService>.Instance);

    private static ProductionService Production(ColorsDbContext db) =>
        new(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

    /// <summary>
    /// The factory's shift closed and a second shift ready to open after it, with the
    /// production lines the factory has.
    /// </summary>
    private static async Task<(FactoryData.Ids Ids, int NextShiftId, DateOnly Day, int Extruder, int Thermo)>
        ReadyForNextShiftAsync(ColorsDbContext db, string suffix)
    {
        var ids = await FactoryData.CreateAsync(db, suffix);
        var next = new Domain.Entities.MasterData.Shift
        {
            Name = $"Next {suffix}",
            StartTime = new TimeOnly(16, 0),
            EndTime = new TimeOnly(0, 0),
        };
        db.Shifts.Add(next);
        await db.SaveChangesAsync();

        var extruder = await db.ShiftLines.Where(l => l.Id == ids.ShiftLineId).Select(l => l.ProductionLineId).FirstAsync();
        var thermo = await db.ShiftLines.Where(l => l.Id == ids.ThermoShiftLineId).Select(l => l.ProductionLineId).FirstAsync();
        var day = await db.ShiftReports.Where(r => r.Id == ids.ShiftReportId).Select(r => r.ProductionDate).FirstAsync();

        var closed = await Shifts(db).CloseAsync(ids.ShiftReportId, ids.UserId);
        Assert.True(closed.IsSuccess, closed.Message);

        return (ids, next.Id, day, extruder, thermo);
    }

    /// <summary>
    /// What the operator does before the first roll of a shift: a newly opened one has no
    /// machine settings, and no roll is logged without them (section 19.74).
    /// </summary>
    private static async Task SetUpExtruderAsync(ColorsDbContext db, int shiftReportId, int extruderLine, int userId)
    {
        var saved = await Shifts(db).UpdateLineAsync(
            shiftReportId,
            extruderLine,
            new UpdateShiftLineRequest(
                null, null, null, null, null, null, [],
                ExtruderSettings: new ExtruderSettingsDto(120m, 185m, 42.5m, 18m)),
            new ShiftActor(userId, IsManager: true));
        Assert.True(saved.IsSuccess, saved.Message);
    }

    /// <summary>
    /// The suite shares one database and one counter. Put it well past where it was, so no
    /// later test is handed a roll code an earlier one already used this minute.
    /// </summary>
    private static async Task RestoreAsync(ColorsDbContext db, int before)
    {
        db.ChangeTracker.Clear();
        var counter = await db.RollNumberCounters.SingleAsync(c => c.Id == 1);
        counter.NextNumber = before + 1000;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Opening_the_extruders_starting_shift_starts_the_roll_numbers_at_01()
    {
        await using var db = fixture.CreateContext();
        var before = (await Production(db).GetRollNumberAsync()).NextNumber;

        try
        {
            var (ids, nextShiftId, day, extruder, thermo) = await ReadyForNextShiftAsync(db, "STS1");

            var opened = await Shifts(db).OpenAsync(
                new OpenShiftReportRequest(day, nextShiftId, ids.UserId, [extruder, thermo], ExtruderStartingShift: true),
                ids.UserId);

            Assert.True(opened.IsSuccess, opened.Message);
            // Marked on the extruder's line only — it is the extruder's count.
            Assert.True(opened.Value!.Lines.Single(l => l.ProductionLineId == extruder).IsStartingShift);
            Assert.False(opened.Value.Lines.Single(l => l.ProductionLineId == thermo).IsStartingShift);

            var number = await Production(db).GetRollNumberAsync();
            Assert.Equal(1, number.NextNumber);
            Assert.NotNull(number.LastResetAt);
            Assert.NotNull(number.LastResetByName);

            // The first roll of the shift is 01.
            var family = new RecipeFamily
            {
                Name = "Family STS1",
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
            var colour = await TestSequences.ColourAsync(db);
            var extruderLine = opened.Value.Lines.Single(l => l.ProductionLineId == extruder).Id;
            await SetUpExtruderAsync(db, opened.Value.Id, extruderLine, ids.UserId);

            var roll = await Production(db).CreateRollAsync(
                new CreateRollRequest(extruderLine, family.Versions[0].Id, colour.Id, ids.NormalProductId, null, null),
                ids.UserId);

            Assert.True(roll.IsSuccess, roll.Message);
            Assert.Equal(1, roll.Value!.RollNumber);
            Assert.StartsWith("01N", roll.Value.RollCode, StringComparison.Ordinal);
        }
        finally
        {
            await RestoreAsync(db, before);
        }
    }

    [Fact]
    public async Task An_ordinary_shift_carries_on_counting()
    {
        await using var db = fixture.CreateContext();
        var (ids, nextShiftId, day, extruder, _) = await ReadyForNextShiftAsync(db, "STS2");
        var before = (await Production(db).GetRollNumberAsync()).NextNumber;

        // Not ticked: the default, and most shifts.
        var opened = await Shifts(db).OpenAsync(
            new OpenShiftReportRequest(day, nextShiftId, ids.UserId, [extruder]),
            ids.UserId);

        Assert.True(opened.IsSuccess, opened.Message);
        Assert.False(opened.Value!.Lines.Single().IsStartingShift);
        Assert.Equal(before, (await Production(db).GetRollNumberAsync()).NextNumber);
    }

    [Fact]
    public async Task A_starting_shift_without_the_extruder_is_refused_and_resets_nothing()
    {
        await using var db = fixture.CreateContext();
        var (ids, nextShiftId, day, _, thermo) = await ReadyForNextShiftAsync(db, "STS3");
        var before = (await Production(db).GetRollNumberAsync()).NextNumber;

        var opened = await Shifts(db).OpenAsync(
            new OpenShiftReportRequest(day, nextShiftId, ids.UserId, [thermo], ExtruderStartingShift: true),
            ids.UserId);

        Assert.Equal("shift.startingNeedsExtruder", opened.MessageCode);
        Assert.Equal(before, (await Production(db).GetRollNumberAsync()).NextNumber);
    }

    /// <summary>A shift opened after the factory's one, with two rolls logged on it (19.56).</summary>
    private static async Task<(FactoryData.Ids Ids, ShiftReportDto Shift, int ExtruderLine, int ThermoLine, int RecipeId, int ColourId)>
        ShiftWithRollsAsync(ColorsDbContext db, string suffix, string familyCode, bool startingShift)
    {
        var (ids, nextShiftId, day, extruder, thermo) = await ReadyForNextShiftAsync(db, suffix);
        var opened = await Shifts(db).OpenAsync(
            new OpenShiftReportRequest(day, nextShiftId, ids.UserId, [extruder, thermo], ExtruderStartingShift: startingShift),
            ids.UserId);
        Assert.True(opened.IsSuccess, opened.Message);

        // A recipe code of its own, so no other test's roll can hold the codes these get.
        var family = new RecipeFamily
        {
            Name = $"Family {suffix}",
            Code = familyCode,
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
        var colour = await TestSequences.ColourAsync(db);
        var extruderLine = opened.Value!.Lines.Single(l => l.ProductionLineId == extruder).Id;
        var thermoLine = opened.Value.Lines.Single(l => l.ProductionLineId == thermo).Id;
        await SetUpExtruderAsync(db, opened.Value.Id, extruderLine, ids.UserId);

        for (var i = 0; i < 2; i++)
        {
            var roll = await Production(db).CreateRollAsync(
                new CreateRollRequest(extruderLine, family.Versions[0].Id, colour.Id, null, DateTimeOffset.UtcNow.AddMinutes(-10 + i), null),
                ids.UserId);
            Assert.True(roll.IsSuccess, roll.Message);
        }

        return (ids, opened.Value, extruderLine, thermoLine, family.Versions[0].Id, colour.Id);
    }

    private static Task<List<Roll>> RollsOfAsync(ColorsDbContext db, int extruderLine) =>
        db.Rolls.AsNoTracking().Where(r => r.Batch.ShiftLineId == extruderLine).OrderBy(r => r.Id).ToListAsync();

    [Fact]
    public async Task Ticking_the_starting_shift_later_numbers_its_rolls_again_and_queues_their_labels()
    {
        await using var db = fixture.CreateContext();
        var before = (await Production(db).GetRollNumberAsync()).NextNumber;

        try
        {
            var (ids, shift, extruderLine, _, recipeId, colourId) = await ShiftWithRollsAsync(db, "STS4", "SQA", startingShift: false);
            var logged = await RollsOfAsync(db, extruderLine);
            var oldBarcodes = logged.Select(r => RollCode.AsBarcode(r.RollCode)).ToList();

            var made = await Shifts(db).SetStartingShiftAsync(shift.Id, true, ids.UserId);

            Assert.True(made.IsSuccess, made.Message);
            Assert.True(made.Value!.Lines.Single(l => l.Id == extruderLine).IsStartingShift);
            db.ChangeTracker.Clear();
            var renumbered = await RollsOfAsync(db, extruderLine);
            Assert.Equal([1, 2], renumbered.Select(r => r.RollNumber));
            Assert.StartsWith("01SQA", renumbered[0].RollCode, StringComparison.Ordinal);
            Assert.StartsWith("02SQA", renumbered[1].RollCode, StringComparison.Ordinal);
            // Everything after the number is the roll's own and stays.
            Assert.Equal(logged[0].RollCode[logged[0].RollCode.IndexOf('S', StringComparison.Ordinal)..], renumbered[0].RollCode[2..]);

            // The old labels stop working; the new ones name the same rolls and are queued.
            var old = await db.Barcodes.AsNoTracking().Where(b => oldBarcodes.Contains(b.Value)).ToListAsync();
            Assert.All(old, b => Assert.False(b.IsActive));
            var fresh = renumbered.Select(r => RollCode.AsBarcode(r.RollCode)).ToList();
            var active = await db.Barcodes.AsNoTracking().Where(b => fresh.Contains(b.Value) && b.IsActive).ToListAsync();
            Assert.Equal(2, active.Count);
            var job = await db.PrintJobs.AsNoTracking().OrderByDescending(j => j.Id).FirstAsync();
            Assert.Equal(fresh.OrderBy(v => v), job.Barcodes.OrderBy(v => v));

            // The next roll carries on from them.
            Assert.Equal(3, (await Production(db).GetRollNumberAsync()).NextNumber);
            var third = await Production(db).CreateRollAsync(
                new CreateRollRequest(extruderLine, recipeId, colourId, null, DateTimeOffset.UtcNow.AddMinutes(-5), null),
                ids.UserId);
            Assert.Equal(3, third.Value!.RollNumber);

            // Taken off again: the shift carries on from the last roll logged before it.
            var lastBefore = await db.Rolls.AsNoTracking()
                .Where(r => r.Batch.ShiftLineId != extruderLine)
                .OrderByDescending(r => r.Id)
                .Select(r => r.RollNumber)
                .FirstAsync();
            var unmade = await Shifts(db).SetStartingShiftAsync(shift.Id, false, ids.UserId);

            Assert.True(unmade.IsSuccess, unmade.Message);
            db.ChangeTracker.Clear();
            Assert.Equal(
                [lastBefore + 1, lastBefore + 2, lastBefore + 3],
                (await RollsOfAsync(db, extruderLine)).Select(r => r.RollNumber));
            Assert.Equal(lastBefore + 4, (await Production(db).GetRollNumberAsync()).NextNumber);
        }
        finally
        {
            await RestoreAsync(db, before);
        }
    }

    [Fact]
    public async Task A_shift_whose_rolls_went_into_the_thermo_or_that_is_closed_keeps_its_numbers()
    {
        await using var db = fixture.CreateContext();
        var before = (await Production(db).GetRollNumberAsync()).NextNumber;

        try
        {
            var (ids, shift, extruderLine, thermoLine, _, _) = await ShiftWithRollsAsync(db, "STS5", "SQB", startingShift: false);
            var logged = await RollsOfAsync(db, extruderLine);

            // A closed shift is not the one being worked.
            var closed = await Shifts(db).SetStartingShiftAsync(ids.ShiftReportId, true, ids.UserId);
            Assert.Equal("shift.startingShiftOpenOnly", closed.MessageCode);

            // A roll at the thermo: its code is on bag labels already.
            db.ThermoProductions.Add(new ThermoProduction
            {
                RollId = logged[1].Id,
                ShiftLineId = thermoLine,
                OperatorUserId = ids.UserId,
                StartedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();

            var refused = await Shifts(db).SetStartingShiftAsync(shift.Id, true, ids.UserId);

            Assert.Equal("shift.startingShiftRollFormed", refused.MessageCode);
            db.ChangeTracker.Clear();
            Assert.Equal(logged.Select(r => r.RollCode), (await RollsOfAsync(db, extruderLine)).Select(r => r.RollCode));
            Assert.False((await db.ShiftLines.AsNoTracking().SingleAsync(l => l.Id == extruderLine)).IsStartingShift);
        }
        finally
        {
            await RestoreAsync(db, before);
        }
    }
}
