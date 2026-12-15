using ClosedXML.Excel;
using Colors.Application.Features.Quality;
using Colors.Application.Features.Thermo;
using Colors.Domain.Entities.Production;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Reports;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Quality;
using Colors.Infrastructure.Services.Thermo;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// Quality Control (specification section 19.46): samples of a roll in the thermo, judged
/// on one piece's weight, the cut, how solid it is and its colour, and the warning a failed
/// sample puts on the thermo until a later one passes.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class QualityTests(DatabaseFixture fixture)
{
    private static ThermoService Thermo(ColorsDbContext db) =>
        new(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

    private static QualityService Quality(ColorsDbContext db) => new(db, TimeProvider.System);

    /// <summary>A roll for the normal plate, in the machine, the plate weighing 8.5–9.5 g.</summary>
    private static async Task<(FactoryData.Ids Ids, int RunId)> RunInMachineAsync(
        ColorsDbContext db, string suffix, bool withRange = true)
    {
        var ids = await FactoryData.CreateAsync(db, suffix);
        if (withRange)
        {
            var saved = await Quality(db).SaveRangeAsync(ids.NormalProductId, new SaveQualityRangeRequest(8.5m, 9.5m));
            Assert.True(saved.IsSuccess, saved.Message);
        }

        var roll = await ThermoTests.AvailableRollAsync(db, ids, suffix);
        var started = await Thermo(db).StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);
        Assert.True(started.IsSuccess, started.Message);

        return (ids, started.Value!.Id);
    }

    private static TakeSampleRequest Sample(
        decimal weight, string cut = "Good", string solid = "Good", string colour = "PureColor") =>
        new(weight, cut, solid, colour);

    [Fact]
    public async Task A_sample_passes_only_when_its_weight_cut_solid_and_colour_all_do()
    {
        await using var db = fixture.CreateContext();
        var (ids, runId) = await RunInMachineAsync(db, "QC1");
        var quality = Quality(db);

        var good = await quality.TakeSampleAsync(runId, Sample(9.0m, "Good", "Acceptable"), ids.UserId);
        Assert.True(good.IsSuccess, good.Message);

        await quality.TakeSampleAsync(runId, Sample(9.8m), ids.UserId);
        await quality.TakeSampleAsync(runId, Sample(9.0m, cut: "Bad"), ids.UserId);
        await quality.TakeSampleAsync(runId, Sample(9.0m, solid: "Bad"), ids.UserId);
        var last = await quality.TakeSampleAsync(runId, Sample(8.5m, colour: "MixColor"), ids.UserId);

        var samples = last.Value!.Samples;
        Assert.Equal([1, 2, 3, 4, 5], samples.Select(s => s.SampleNumber));
        Assert.True(samples[0].Passed);
        Assert.Empty(samples[0].Failures);
        Assert.Equal(["weight"], samples[1].Failures);
        Assert.Equal(["cut"], samples[2].Failures);
        Assert.Equal(["solid"], samples[3].Failures);
        // 8.5 g is the bottom of the range, and inside it: only the colour fails.
        Assert.Equal(["colour"], samples[4].Failures);
        Assert.All(samples.Skip(1), s => Assert.False(s.Passed));
    }

    [Fact]
    public async Task A_failed_sample_warns_the_thermo_until_a_later_one_passes()
    {
        await using var db = fixture.CreateContext();
        var (ids, runId) = await RunInMachineAsync(db, "QC2");
        var quality = Quality(db);

        await quality.TakeSampleAsync(runId, Sample(10.2m, cut: "Bad"), ids.UserId);

        var warned = (await Thermo(db).GetRunsAsync(currentShiftOnly: true)).Single(r => r.Id == runId);
        Assert.NotNull(warned.QualityWarning);
        Assert.Equal(1, warned.QualityWarning.SampleNumber);
        Assert.Equal(["weight", "cut"], warned.QualityWarning.Failures);

        // Fixed: the next sample passes, and the warning goes.
        await quality.TakeSampleAsync(runId, Sample(9.1m), ids.UserId);
        var fixedRun = (await Thermo(db).GetRunsAsync(currentShiftOnly: true)).Single(r => r.Id == runId);
        Assert.Null(fixedRun.QualityWarning);

        var board = await quality.GetBoardAsync();
        Assert.False(board.InMachine.Single(r => r.RunId == runId).HasWarning);
    }

    [Fact]
    public async Task Samples_are_taken_only_while_the_roll_is_in_the_machine()
    {
        await using var db = fixture.CreateContext();
        var (ids, runId) = await RunInMachineAsync(db, "QC3");
        var quality = Quality(db);

        await quality.TakeSampleAsync(runId, Sample(9.0m), ids.UserId);
        var finished = await Thermo(db).FinishRunAsync(runId, new FinishThermoRunRequest(null));
        Assert.True(finished.IsSuccess, finished.Message);

        var late = await quality.TakeSampleAsync(runId, Sample(9.0m), ids.UserId);
        Assert.Equal("quality.rollOutOfMachine", late.MessageCode);

        // Out of the machine on the open shift: still there to read, with its sample.
        var board = await quality.GetBoardAsync();
        Assert.DoesNotContain(board.InMachine, r => r.RunId == runId);
        var read = Assert.Single(board.Finished, r => r.RunId == runId);
        Assert.Single(read.Samples);
        Assert.False(read.InMachine);
    }

    [Fact]
    public async Task A_product_with_no_weight_range_cannot_have_its_samples_judged()
    {
        await using var db = fixture.CreateContext();
        var (ids, runId) = await RunInMachineAsync(db, "QC4", withRange: false);

        var refused = await Quality(db).TakeSampleAsync(runId, Sample(9.0m), ids.UserId);

        Assert.Equal("quality.noRange", refused.MessageCode);
        Assert.False(await db.QualitySamples.AnyAsync(s => s.ThermoProductionId == runId));
    }

    [Fact]
    public async Task A_sample_keeps_the_range_it_was_judged_by()
    {
        await using var db = fixture.CreateContext();
        var (ids, runId) = await RunInMachineAsync(db, "QC5");
        var quality = Quality(db);

        await quality.TakeSampleAsync(runId, Sample(9.0m), ids.UserId);

        // The range moves on; the sample taken under the old one does not change.
        await quality.SaveRangeAsync(ids.NormalProductId, new SaveQualityRangeRequest(10m, 11m));

        var run = (await quality.GetBoardAsync()).InMachine.Single(r => r.RunId == runId);
        var sample = Assert.Single(run.Samples);
        Assert.True(sample.Passed);
        Assert.Equal((8.5m, 9.5m), (sample.MinPieceWeight, sample.MaxPieceWeight));
        Assert.Equal((10m, 11m), (run.MinPieceWeight!.Value, run.MaxPieceWeight!.Value));
    }

    [Fact]
    public async Task A_weight_range_is_both_ends_the_lowest_first_or_none()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "QC6");
        var quality = Quality(db);

        Assert.Equal("quality.rangeInvalid",
            (await quality.SaveRangeAsync(ids.NormalProductId, new SaveQualityRangeRequest(9.5m, 8.5m))).MessageCode);
        Assert.Equal("quality.rangeInvalid",
            (await quality.SaveRangeAsync(ids.NormalProductId, new SaveQualityRangeRequest(8.5m, null))).MessageCode);

        Assert.True((await quality.SaveRangeAsync(ids.NormalProductId, new SaveQualityRangeRequest(8.5m, 9.5m))).IsSuccess);
        var cleared = await quality.SaveRangeAsync(ids.NormalProductId, new SaveQualityRangeRequest(null, null));
        Assert.True(cleared.IsSuccess, cleared.Message);
        Assert.Null(cleared.Value!.MinPieceWeight);
    }

    [Fact]
    public async Task The_shift_report_lists_every_sample_taken_on_the_shift_with_the_totals()
    {
        // Section 19.67: a sample belongs to the shift its roll was on when it was taken, so
        // a roll carried into the next shift takes its later samples there.
        await using var db = fixture.CreateContext();
        var (ids, runId) = await RunInMachineAsync(db, "QRP1");
        var quality = Quality(db);

        await quality.TakeSampleAsync(runId, Sample(9.0m), ids.UserId);
        await quality.TakeSampleAsync(runId, Sample(9.0m, cut: "Bad"), ids.UserId);

        // Carried into the next shift, where it is sampled once more.
        var next = await FactoryData.CreateAsync(db, "QRP1N");
        var run = await db.ThermoProductions.SingleAsync(p => p.Id == runId);
        run.ShiftLineId = next.ThermoShiftLineId;
        db.ThermoRunCarryOvers.Add(new ThermoRunCarryOver
        {
            ThermoProductionId = runId,
            FromShiftLineId = ids.ThermoShiftLineId,
            ToShiftLineId = next.ThermoShiftLineId,
            CarriedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        await Task.Delay(20);
        await quality.TakeSampleAsync(runId, Sample(9.2m), ids.UserId);

        var first = (await quality.GetShiftReportAsync(ids.ShiftReportId)).Value!;
        Assert.Equal((2, 1, 1, 50m), (first.Totals.Samples, first.Totals.Passed, first.Totals.Failed, first.Totals.PassRate));
        var roll = Assert.Single(first.Rolls);
        Assert.Equal([1, 2], roll.Samples.Select(s => s.SampleNumber));
        var product = Assert.Single(first.Products);
        Assert.Equal(2, product.Samples);

        var second = (await quality.GetShiftReportAsync(next.ShiftReportId)).Value!;
        Assert.Equal(3, Assert.Single(Assert.Single(second.Rolls).Samples).SampleNumber);
        Assert.Equal(100m, second.Totals.PassRate);

        Assert.Equal("shift.notFound", (await quality.GetShiftReportAsync(-1)).MessageCode);

        // The Excel file holds both samples, and what failed the second.
        using var book = new XLWorkbook(new MemoryStream(new QualityShiftReportExcel().Build(first, TimeSpan.FromHours(3))));
        var cells = book.Worksheet(1).CellsUsed().Select(c => c.GetFormattedString()).ToList();
        Assert.Equal(2, cells.Count(c => c == roll.RollCode));
        Assert.Contains("Failed: bad cut", cells);
    }
}
