using Colors.Infrastructure.Services.Pallets;
using Colors.Application.Features.Pallets;
using Colors.Application.Features.Production;
using Colors.Application.Features.Thermo;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Production;
using Colors.Infrastructure.Services.Thermo;
using Colors.Infrastructure.Services.Trace;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// Line 2 — forming, counting and the bags that come out (specification section 9).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class ThermoTests(DatabaseFixture fixture)
{
    private static ThermoService NewService(ColorsDbContext db) =>
        new(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

    private static ProductionService NewProduction(ColorsDbContext db) =>
        new(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

    /// <summary>
    /// A roll off the extruder, measured, and therefore ready for the thermo. Built
    /// through the real service so the test stands on the same path the factory uses.
    /// </summary>
    internal static async Task<RollDto> AvailableRollAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        string suffix,
        bool absorbent = false)
    {
        var colour = await TestSequences.ColourAsync(db);
        var productType = await db.ProductTypes.FirstAsync();

        var family = new RecipeFamily
        {
            Name = $"Family {suffix}",
            Code = absorbent ? "Abs" : "N",
            IsAbsorbent = absorbent,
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

        var production = NewProduction(db);

        var roll = await production.LogRollAsync(
            db, new CreateRollRequest(
                ids.ShiftLineId,
                family.Versions[0].Id,
                colour.Id,
                family.IsAbsorbent ? ids.AbsorbentProductId : ids.NormalProductId,
                null,
                null),
            ids.UserId);
        Assert.True(roll.IsSuccess, roll.Message);

        await production.MeasureRollAsync(roll.Value!.Id, new MeasureRollRequest(95m, 1200m), ids.UserId);
        var measured = await RollTesting.TestFullyAsync(db, roll.Value!.Id, ids.UserId, family.IsAbsorbent);
        Assert.True(measured.IsSuccess, measured.Message);

        return measured.Value!;
    }

    /// <summary>A run started and finished, ready to be counted.</summary>
    private static async Task<ThermoRunDto> FinishedRunAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        string suffix,
        bool absorbent = false)
    {
        var roll = await AvailableRollAsync(db, ids, suffix, absorbent);
        var service = NewService(db);

        var started = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);
        Assert.True(started.IsSuccess, started.Message);

        var finished = await service.FinishRunAsync(
            started.Value!.Id,
            new FinishThermoRunRequest(started.Value.StartedAt.AddMinutes(50)));
        Assert.True(finished.IsSuccess, finished.Message);

        return finished.Value!;
    }

    [Fact]
    public async Task Scanning_a_roll_starts_a_run_and_takes_it_out_of_stock()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR1");
        var roll = await AvailableRollAsync(db, ids, "THR1");

        // The operator scans. He never types the roll number, recipe, colour or product.
        var run = await NewService(db).StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        Assert.True(run.IsSuccess, run.Message);
        Assert.Equal(roll.RollCode, run.Value!.RollCode);

        var saved = await db.Rolls.AsNoTracking().FirstAsync(r => r.Id == roll.Id);
        Assert.Equal(RollStatus.InThermo, saved.Status);
    }

    [Fact]
    public async Task A_roll_that_has_not_been_measured_cannot_be_formed()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR2");
        var roll = await AvailableRollAsync(db, ids, "THR2");

        var entity = await db.Rolls.FirstAsync(r => r.Id == roll.Id);
        entity.Status = RollStatus.NeedsTest;
        await db.SaveChangesAsync();

        // Once the roll is formed into plates there is nothing left to measure.
        var run = await NewService(db).StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        Assert.False(run.IsSuccess);
        Assert.Contains("measured", run.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_roll_is_formed_once()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR3");
        var roll = await AvailableRollAsync(db, ids, "THR3");
        var service = NewService(db);

        await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        var again = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        Assert.False(again.IsSuccess);
    }

    [Fact]
    public async Task A_line_that_does_not_form_bags_refuses_the_run()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR4");
        var roll = await AvailableRollAsync(db, ids, "THR4");

        // The extruder line, which has no mould and does not form anything.
        var run = await NewService(db).StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ShiftLineId, null, null),
            ids.UserId);

        Assert.False(run.IsSuccess);
        Assert.Contains("does not form bags", run.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_total_time_is_worked_out_from_the_two_timestamps()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR6");
        var run = await FinishedRunAsync(db, ids, "THR6");

        // الزمن الكلي on the paper form. Never stored, so it can never disagree.
        Assert.Equal(50, run.TotalTimeMinutes);
    }

    [Fact]
    public async Task Saving_the_counts_creates_a_bag_each_with_its_own_barcode()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR7");
        var run = await FinishedRunAsync(db, ids, "THR7");

        var counted = await NewService(db).SaveTestReportAsync(
            run.Id,
            new SaveThermoTestRequest(14, 4.2m, 10.5m, 0m, null),
            ids.UserId);

        Assert.True(counted.IsSuccess, counted.Message);
        Assert.Equal(14, counted.Value!.Bags.Count);

        // A bag nobody can scan cannot go on a pallet, so the labels and the bags are
        // one act.
        Assert.All(counted.Value.Bags, bag =>
            Assert.StartsWith("B", bag.Barcode, StringComparison.Ordinal));

        Assert.Equal(14, counted.Value.Bags.Select(b => b.Barcode).Distinct().Count());
    }

    [Fact]
    public async Task The_piece_count_is_the_bags_times_the_product()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR8");
        var run = await FinishedRunAsync(db, ids, "THR8");

        var counted = await NewService(db).SaveTestReportAsync(
            run.Id,
            new SaveThermoTestRequest(14, 4.2m, 10.5m, 0m, null),
            ids.UserId);

        // The real form: 14 bags → 7000 plates, at 500 to a bag.
        Assert.Equal(7000, counted.Value!.TestReport!.PieceCount);
        Assert.All(counted.Value.Bags, bag => Assert.Equal(500, bag.PieceCount));
    }

    [Fact]
    public async Task The_piece_count_does_not_change_when_the_product_is_edited_later()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR9");
        var run = await FinishedRunAsync(db, ids, "THR9");

        await NewService(db).SaveTestReportAsync(
            run.Id,
            new SaveThermoTestRequest(10, 4.2m, 10.5m, 0m, null),
            ids.UserId);

        // Somebody corrects the product in Master Data next year.
        var product = await db.Products.FirstAsync(p => p.Id == ids.NormalProductId);
        product.PiecesPerBag = 480;
        await db.SaveChangesAsync();

        var again = await NewService(db).GetRunAsync(run.Id);

        // History must still say what it said. This is why the count is stored and not
        // worked out live (specification section 0.1).
        Assert.Equal(5000, again.Value!.TestReport!.PieceCount);
    }

    [Fact]
    public async Task Nobody_chooses_the_product_the_mould_and_the_recipe_do()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR10");

        var normalRun = await FinishedRunAsync(db, ids, "THR10a");
        var normal = await NewService(db).SaveTestReportAsync(
            normalRun.Id, new SaveThermoTestRequest(5, 4m, 10m, 0m, null), ids.UserId);

        var absorbentRun = await FinishedRunAsync(db, ids, "THR10b", absorbent: true);
        var absorbent = await NewService(db).SaveTestReportAsync(
            absorbentRun.Id, new SaveThermoTestRequest(5, 4m, 10m, 12.5m, null), ids.UserId);

        // Same mould, two products. Which one comes out is what was mixed into the roll.
        Assert.Equal(ids.NormalProductId, normal.Value!.TestReport!.ProductId);
        Assert.Equal(ids.AbsorbentProductId, absorbent.Value!.TestReport!.ProductId);
    }

    [Fact]
    public async Task An_absorbency_on_a_normal_roll_is_refused()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR11");
        var run = await FinishedRunAsync(db, ids, "THR11");

        // Absorbency comes from what was mixed, so a Normal roll cannot have absorbed
        // anything — this is somebody filling in the wrong row.
        var counted = await NewService(db).SaveTestReportAsync(
            run.Id,
            new SaveThermoTestRequest(10, 4.2m, 10.5m, 12.5m, null),
            ids.UserId);

        Assert.False(counted.IsSuccess);
        Assert.Contains("not absorbent", counted.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Bags_entered_while_the_roll_runs_add_up_and_the_entry_after_it_comes_out_closes_the_count()
    {
        // The bags come off while the roll is still forming, so they are entered as they are
        // packed, each entry adding to the total; the one after the roll comes out is the
        // last (section 19.35).
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR13");
        var roll = await AvailableRollAsync(db, ids, "THR13");
        var service = NewService(db);

        var started = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);
        var runId = started.Value!.Id;

        var first = await service.SaveTestReportAsync(
            runId, new SaveThermoTestRequest(10, 4.2m, 10.5m, 0m, null), ids.UserId);
        Assert.True(first.IsSuccess, first.Message);
        Assert.Equal(10, first.Value!.Bags.Count);
        Assert.Null(first.Value.TestReport!.CountClosedAt);
        // Half a count is not a loss: the scrap waits for the whole of it.
        Assert.Null(first.Value.ScrapWeight);

        // Later entries are counts only, and their bags weigh what the first ones did.
        var second = await service.SaveTestReportAsync(
            runId, new SaveThermoTestRequest(5, null, null, null, null), ids.UserId);
        Assert.True(second.IsSuccess, second.Message);
        Assert.Equal(15, second.Value!.TestReport!.BagCount);
        Assert.Equal(15, second.Value.Bags.Count);
        Assert.All(second.Value.Bags, bag => Assert.Equal(10.5m, bag.Weight));

        // Nothing is an entry only as the last one.
        var nothing = await service.SaveTestReportAsync(
            runId, new SaveThermoTestRequest(0, null, null, null, null), ids.UserId);
        Assert.False(nothing.IsSuccess);

        var waiting = await service.GetRunsAsync(openOnly: true);
        Assert.True(waiting.Single(r => r.Id == runId).NeedsTest);

        await service.FinishRunAsync(runId, new FinishThermoRunRequest(null));

        // Out of the machine and nothing more came off: zero closes the count.
        var last = await service.SaveTestReportAsync(
            runId, new SaveThermoTestRequest(0, null, null, null, null), ids.UserId);
        Assert.True(last.IsSuccess, last.Message);
        Assert.Equal(15, last.Value!.TestReport!.BagCount);
        Assert.NotNull(last.Value.TestReport.CountClosedAt);
        Assert.Equal([10, 5, 0], last.Value.TestReport.Additions!.Select(a => a.BagCount));
        Assert.True(last.Value.TestReport.Additions![2].AfterRunEnded);

        Assert.DoesNotContain(await service.GetRunsAsync(openOnly: true), r => r.Id == runId);

        var after = await service.SaveTestReportAsync(
            runId, new SaveThermoTestRequest(2, null, null, null, null), ids.UserId);
        Assert.False(after.IsSuccess);
        Assert.Contains("already been counted", after.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_first_bags_need_the_weights()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR13W");
        var roll = await AvailableRollAsync(db, ids, "THR13W");
        var service = NewService(db);

        var started = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        var bare = await service.SaveTestReportAsync(
            started.Value!.Id, new SaveThermoTestRequest(10, null, null, null, null), ids.UserId);

        Assert.False(bare.IsSuccess);
        Assert.Contains("weight", bare.Message!, StringComparison.OrdinalIgnoreCase);
        Assert.False(await db.ProducedBags.AnyAsync(b => b.ThermoProductionId == started.Value.Id));
    }

    [Fact]
    public async Task Finishing_a_run_marks_the_roll_processed()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR14");
        var run = await FinishedRunAsync(db, ids, "THR14");

        var roll = await db.Rolls.AsNoTracking().FirstAsync(r => r.Id == run.RollId);
        Assert.Equal(RollStatus.Processed, roll.Status);
    }

    [Fact]
    public async Task A_run_is_counted_once()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR15");
        var run = await FinishedRunAsync(db, ids, "THR15");
        var request = new SaveThermoTestRequest(6, 4m, 10m, 0m, null);

        await NewService(db).SaveTestReportAsync(run.Id, request, ids.UserId);
        var again = await NewService(db).SaveTestReportAsync(run.Id, request, ids.UserId);

        Assert.False(again.IsSuccess);
    }

    [Fact]
    public async Task The_rolls_own_measurements_are_shown_not_asked_for_again()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR16");
        var run = await FinishedRunAsync(db, ids, "THR16");

        // They are on the paper form in this position, so the man expects to see them —
        // but they already exist against the roll and are never re-entered.
        Assert.NotNull(run.RollReadings);
        Assert.Equal(95m, run.RollReadings.Weight);
        Assert.Equal(1.2m, run.RollReadings.AverageThickness);
    }

    [Fact]
    public async Task The_run_says_what_it_threw_away()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR16b");
        var run = await FinishedRunAsync(db, ids, "THR16b");
        var service = NewService(db);

        // Finished but not counted: the plates are not known yet, so neither is the
        // scrap. A dash on the screen, never a zero — zero would read as a run that
        // wasted nothing.
        Assert.Null(run.ScrapWeight);

        // 10 bags of 500 plates at 10 g each = 5,000 plates = 50 kg of product, out of
        // a 95 kg roll.
        var counted = await service.SaveTestReportAsync(
            run.Id, new SaveThermoTestRequest(10, 10m, 10m, 0m, null), ids.UserId);

        Assert.True(counted.IsSuccess, counted.Message);
        Assert.Equal(45m, counted.Value!.ScrapWeight);

        // And it is the thermo's own fact, so it comes back on the list the operator
        // reads — not only on a screen belonging to the recycler
        // (specification section 9).
        var listed = (await service.GetRunsAsync(ids.ThermoShiftLineId))
            .First(r => r.Id == run.Id);

        Assert.Equal(45m, listed.ScrapWeight);

        // The roll's weight comes with it, so the share can be worked out for display:
        // 45 of 95 kg. A share of the ROLL, unlike the recycler's loss.
        Assert.Equal(95m, listed.RollWeight);
    }

    [Fact]
    public async Task A_run_whose_roll_was_never_weighed_has_no_waste_figure()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR16c");
        var run = await FinishedRunAsync(db, ids, "THR16c");
        var service = NewService(db);

        await service.SaveTestReportAsync(
            run.Id, new SaveThermoTestRequest(10, 10m, 10m, 0m, null), ids.UserId);

        // Take the roll's weight away. Without it there is nothing to subtract from, and a
        // run that cannot say what it lost must not claim it lost nothing.
        var roll = await db.Rolls.FirstAsync(r => r.Id == run.RollId);
        roll.Weight = null;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var reloaded = await service.GetRunAsync(run.Id);

        Assert.True(reloaded.IsSuccess, reloaded.Message);
        Assert.Null(reloaded.Value!.ScrapWeight);
    }

    [Fact]
    public async Task A_formed_roll_leaves_the_available_list()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR17");
        var roll = await AvailableRollAsync(db, ids, "THR17");
        var service = NewService(db);

        Assert.Contains(await service.GetAvailableRollsAsync(), r => r.Id == roll.Id);

        await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        Assert.DoesNotContain(await service.GetAvailableRollsAsync(), r => r.Id == roll.Id);
    }

    [Fact]
    public async Task A_label_from_another_factory_is_refused()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR18");

        var run = await NewService(db).StartRunAsync(
            new StartThermoRunRequest("R999999", null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        Assert.False(run.IsSuccess);
    }

    [Fact]
    public async Task A_bag_label_scanned_into_the_roll_box_is_refused()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR21");
        var run = await FinishedRunAsync(db, ids, "THR21");

        var counted = await NewService(db).SaveTestReportAsync(
            run.Id, new SaveThermoTestRequest(3, 4m, 10m, 0m, null), ids.UserId);

        var bagLabel = counted.Value!.Bags[0].Barcode;

        var roll = await AvailableRollAsync(db, ids, "THR21b");
        Assert.NotNull(roll);

        // A wrong kind of label comes back from the barcode table as a *successful*
        // lookup carrying "that is a bag, not a roll". Without checking the type, a bag
        // whose id happened to match a roll's would quietly be formed instead.
        var started = await NewService(db).StartRunAsync(
            new StartThermoRunRequest(bagLabel, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        Assert.False(started.IsSuccess);
        Assert.Contains("not a roll", started.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_database_refuses_a_second_run_for_the_same_roll()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THR19");
        var roll = await AvailableRollAsync(db, ids, "THR19");

        await NewService(db).StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        // Written straight to the table, past every check in the service and past EF's
        // own one-to-one tracking. A roll goes in whole and is never split, so the
        // unique index is the backstop that no code path can evade — and only raw SQL
        // gets close enough to prove it is really there.
        var duplicate = () => db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "ThermoProductions"
                 ("RollId", "ShiftLineId", "OperatorUserId", "StartedAt")
             VALUES ({roll.Id}, {ids.ThermoShiftLineId}, {ids.UserId}, NOW())
             """);

        await Assert.ThrowsAsync<Npgsql.PostgresException>(duplicate);
    }

    // ------------------------------------------------ the product comes from the roll (19.9)

    [Fact]
    public async Task The_bags_are_the_product_the_roll_was_made_for()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THRM1");
        var colour = await TestSequences.ColourAsync(db);

        // Nothing on the thermo line says what is in the machine. A lunch-box roll is a
        // lunch box from the moment it is made, whatever line it is formed on.
        var productType = await db.ProductTypes.FirstAsync();
        var lunchBox = new Product
        {
            Name = "Lunch Box THRM1",
            ProductTypeId = productType.Id,
            IsAbsorbent = false,
            PiecesPerBag = 250,
            SmallBagsPerBag = 1,
            LargeBagsPerBag = 0,
            BagsPerPallet = 21,
        };
        db.Products.Add(lunchBox);

        var family = new RecipeFamily
        {
            Name = "Family THRM1",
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

        var production = NewProduction(db);
        var roll = await production.LogRollAsync(
            db, new CreateRollRequest(
                ids.ShiftLineId, family.Versions[0].Id, colour.Id, lunchBox.Id, null, null),
            ids.UserId);
        Assert.True(roll.IsSuccess, roll.Message);

        await production.MeasureRollAsync(roll.Value!.Id, new MeasureRollRequest(95m, 1200m), ids.UserId);
        var measured = await production.SaveTestReportAsync(
            roll.Value!.Id,
            new SaveRollTestRequest(9m, 3.2m, 3.2m, 3.2m, 3.2m, null),
            ids.UserId);
        Assert.True(measured.IsSuccess, measured.Message);

        var service = NewService(db);
        var started = await service.StartRunAsync(
            new StartThermoRunRequest(measured.Value!.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);
        Assert.True(started.IsSuccess, started.Message);
        Assert.Equal(lunchBox.Name, started.Value!.ProductName);

        var finished = await service.FinishRunAsync(
            started.Value.Id,
            new FinishThermoRunRequest(started.Value.StartedAt.AddMinutes(50)));
        Assert.True(finished.IsSuccess, finished.Message);

        var counted = await service.SaveTestReportAsync(
            started.Value.Id,
            new SaveThermoTestRequest(2, 4.2m, 10.5m, 0m, null),
            ids.UserId);
        Assert.True(counted.IsSuccess, counted.Message);
        Assert.All(counted.Value!.Bags, bag => Assert.Equal(lunchBox.Name, bag.ProductName));
    }

    /// <summary>A roll naming no product, as every roll does since section 19.17.</summary>
    private static async Task<RollDto> UnnamedRollAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        string suffix,
        bool absorbent = false)
    {
        var roll = await AvailableRollAsync(db, ids, suffix, absorbent);
        var stored = await db.Rolls.SingleAsync(r => r.Id == roll.Id);
        stored.ProductId = null;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return roll;
    }

    [Fact]
    public async Task A_roll_takes_the_product_the_thermo_is_making_on_the_shift()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THRM2");
        var roll = await UnnamedRollAsync(db, ids, "THRM2");
        var service = NewService(db);

        // Nothing set yet: every shift starts with no product.
        var asked = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);
        Assert.Equal("thermo.noProductForShift", asked.MessageCode);

        var set = await service.SetLineProductAsync(
            ids.ThermoShiftLineId, new SetThermoProductRequest(ids.NormalProductId), ids.UserId);
        Assert.True(set.IsSuccess, set.Message);

        // Set once, every roll put in takes it — written onto the roll.
        var started = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        Assert.True(started.IsSuccess, started.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(ids.NormalProductId, (await db.Rolls.SingleAsync(r => r.Id == roll.Id)).ProductId);
    }

    [Fact]
    public async Task A_roll_whose_recipe_does_not_make_the_product_is_refused()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THRM3");
        var absorbentRoll = await UnnamedRollAsync(db, ids, "THRM3", absorbent: true);
        var service = NewService(db);

        await service.SetLineProductAsync(
            ids.ThermoShiftLineId, new SetThermoProductRequest(ids.NormalProductId), ids.UserId);

        var refused = await service.StartRunAsync(
            new StartThermoRunRequest(absorbentRoll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId);

        Assert.Equal("thermo.rollDoesNotMakeProduct", refused.MessageCode);
        db.ChangeTracker.Clear();
        var stored = await db.Rolls.SingleAsync(r => r.Id == absorbentRoll.Id);
        Assert.Null(stored.ProductId);
        Assert.Equal(RollStatus.Available, stored.Status);
    }

    [Fact]
    public async Task Each_change_of_product_is_kept_and_a_new_shift_starts_with_none()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "THRM4");
        var service = NewService(db);

        await service.SetLineProductAsync(
            ids.ThermoShiftLineId, new SetThermoProductRequest(ids.NormalProductId), ids.UserId);
        // The same again is no change.
        await service.SetLineProductAsync(
            ids.ThermoShiftLineId, new SetThermoProductRequest(ids.NormalProductId), ids.UserId);
        var changed = await service.SetLineProductAsync(
            ids.ThermoShiftLineId, new SetThermoProductRequest(ids.AbsorbentProductId), ids.UserId);

        Assert.True(changed.IsSuccess, changed.Message);
        Assert.Equal(ids.AbsorbentProductId, changed.Value!.ProductId);
        Assert.Equal(
            [ids.AbsorbentProductId, ids.NormalProductId],
            changed.Value.Changes.Select(c => c.ProductId).ToList());
        Assert.All(changed.Value.Changes, c => Assert.NotEqual("—", c.SetByName));

        // Not on a line that does not form bags.
        var extruder = await service.SetLineProductAsync(
            ids.ShiftLineId, new SetThermoProductRequest(ids.NormalProductId), ids.UserId);
        Assert.Equal("thermo.lineFormsNoBags", extruder.MessageCode);

        // The next shift is a new thermo line, with nothing set on it.
        var next = await FactoryData.CreateAsync(db, "THRM4B");
        var fresh = await service.GetLineProductAsync(next.ThermoShiftLineId);
        Assert.Null(fresh.Value!.ProductId);
        Assert.Empty(fresh.Value.Changes);
    }

    // ---------- a roll taken out unfinished (section 19.23) ----------

    private static async Task<ThermoRunDto> StartAsync(ThermoService service, FactoryData.Ids ids, RollDto roll)
    {
        var started = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null), ids.UserId);
        Assert.True(started.IsSuccess, started.Message);
        return started.Value!;
    }

    [Fact]
    public async Task A_roll_taken_out_unfinished_needs_a_reason_and_goes_back_to_stock()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "TUN1");
        var roll = await AvailableRollAsync(db, ids, "TUN1");
        var service = NewService(db);
        var run = await StartAsync(service, ids, roll);

        var silent = await service.LeaveUnfinishedAsync(run.Id, new LeaveRunUnfinishedRequest("   "));
        Assert.Equal("thermo.unfinishedReasonRequired", silent.MessageCode);

        var left = await service.LeaveUnfinishedAsync(run.Id, new LeaveRunUnfinishedRequest("Mould jammed"));

        Assert.True(left.IsSuccess, left.Message);
        Assert.True(left.Value!.LeftUnfinished);
        Assert.Equal("Mould jammed", left.Value.UnfinishedReason);
        Assert.NotNull(left.Value.FinishedAt);
        Assert.Equal(RollStatus.NotCompleted, (await db.Rolls.AsNoTracking().SingleAsync(r => r.Id == roll.Id)).Status);

        // Back on the list of rolls the thermo can take, marked as not completed.
        var available = await service.GetAvailableRollsAsync();
        Assert.True(available.Single(r => r.Id == roll.Id).NotCompleted);

        // Out is out: it cannot be taken out a second time.
        var again = await service.LeaveUnfinishedAsync(run.Id, new LeaveRunUnfinishedRequest("Twice"));
        Assert.Equal("thermo.alreadyOut", again.MessageCode);
    }

    [Fact]
    public async Task A_roll_worked_twice_is_counted_each_time_and_weighed_once()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "TUN2");
        var roll = await AvailableRollAsync(db, ids, "TUN2");
        var service = NewService(db);

        // First time in: stopped part-way, and what it made so far counted.
        var first = await StartAsync(service, ids, roll);
        await service.LeaveUnfinishedAsync(first.Id, new LeaveRunUnfinishedRequest("Power cut"));
        var firstCount = await service.SaveTestReportAsync(
            first.Id, new SaveThermoTestRequest(2, 4.2m, 10.5m, 0m, null), ids.UserId);
        Assert.True(firstCount.IsSuccess, firstCount.Message);
        // Its scrap is not said here: the roll is not finished.
        Assert.Null(firstCount.Value!.ScrapWeight);

        // Second time in: finished and counted.
        var second = await StartAsync(service, ids, roll);
        var finished = await service.FinishRunAsync(second.Id, new FinishThermoRunRequest(second.StartedAt.AddMinutes(30)));
        Assert.True(finished.IsSuccess, finished.Message);
        var secondCount = await service.SaveTestReportAsync(
            second.Id, new SaveThermoTestRequest(3, 4.2m, 10.5m, 0m, null), ids.UserId);
        Assert.True(secondCount.IsSuccess, secondCount.Message);

        Assert.Equal(RollStatus.Processed, (await db.Rolls.AsNoTracking().SingleAsync(r => r.Id == roll.Id)).Status);

        // The roll's weight against the plates of both runs.
        var pieces = firstCount.Value.TestReport!.PieceCount + secondCount.Value!.TestReport!.PieceCount;
        var rollWeight = finished.Value!.RollReadings!.Weight;
        Assert.Equal(Math.Round(rollWeight - (pieces * 4.2m / 1000m), 3), secondCount.Value.ScrapWeight);

        // In the shift's report the roll weighs once, and the two runs say what they were.
        var report = (await new Colors.Infrastructure.Services.Reports.ThermoShiftReportService(db)
            .GetAsync(ids.ShiftReportId)).Value!;
        Assert.Equal(rollWeight, report.TotalRollWeight);
        var rows = report.Rolls.Where(r => r.RollCode == roll.RollCode).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.LeftUnfinished && r.RollWeight == null && r.UnfinishedReason == "Power cut");
        Assert.Contains(rows, r => r.WorkedBefore && r.RollWeight == rollWeight);
        var product = Assert.Single(report.Products);
        Assert.Equal(rollWeight, product.RollWeight);
        Assert.Equal(pieces, product.PieceCount);
    }

    [Fact]
    public async Task A_roll_is_finished_by_one_run_only()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "TUN3");
        var roll = await AvailableRollAsync(db, ids, "TUN3");
        var service = NewService(db);
        var run = await StartAsync(service, ids, roll);
        await service.FinishRunAsync(run.Id, new FinishThermoRunRequest(run.StartedAt.AddMinutes(30)));

        // Formed: it is not back in stock, so it cannot go in again.
        var again = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null), ids.UserId);

        Assert.False(again.IsSuccess);
    }

    // ---------- bag codes (section 19.25) ----------
    // Each test counts on a day of its own, far from today, so the day's count is its
    // alone even though every test shares one database.

    private static ThermoService ServiceAt(ColorsDbContext db, TimeProvider clock) =>
        new(db, new BarcodeService(db, clock), clock);

    [Fact]
    public async Task Each_bag_is_coded_with_its_number_that_day_and_the_time()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "BGC1");
        var first = await FinishedRunAsync(db, ids, "BGC1");
        var second = await FinishedRunAsync(db, ids, "BGC1b");

        // 14:58 UTC is 17:58 in the factory, three hours ahead.
        var clock = new TestClock(new DateTimeOffset(2091, 3, 4, 14, 58, 0, TimeSpan.Zero));
        var service = ServiceAt(db, clock);

        var a = await service.SaveTestReportAsync(
            first.Id, new SaveThermoTestRequest(3, 4m, 10m, 0m, null, UtcOffsetMinutes: 180), ids.UserId);
        var b = await service.SaveTestReportAsync(
            second.Id, new SaveThermoTestRequest(2, 4m, 10m, 0m, null, UtcOffsetMinutes: 180), ids.UserId);

        Assert.True(a.IsSuccess, a.Message);
        Assert.True(b.IsSuccess, b.Message);

        // The count runs on across the day's runs: 001 to 003, then 004 and 005.
        Assert.Equal(
            ["B0010403911758", "B0020403911758", "B0030403911758"],
            a.Value!.Bags.Select(x => x.Barcode).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["B0040403911758", "B0050403911758"],
            b.Value!.Bags.Select(x => x.Barcode).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_bag_count_starts_again_at_midnight_where_shift_B_ends()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "BGC2");
        var late = await FinishedRunAsync(db, ids, "BGC2");
        var early = await FinishedRunAsync(db, ids, "BGC2b");

        // 23:59 on the factory's clock, then two minutes later — the next day.
        var clock = new TestClock(new DateTimeOffset(2091, 5, 6, 20, 59, 0, TimeSpan.Zero));
        var service = ServiceAt(db, clock);

        var beforeMidnight = await service.SaveTestReportAsync(
            late.Id, new SaveThermoTestRequest(2, 4m, 10m, 0m, null, UtcOffsetMinutes: 180), ids.UserId);
        clock.Advance(TimeSpan.FromMinutes(2));
        var afterMidnight = await service.SaveTestReportAsync(
            early.Id, new SaveThermoTestRequest(1, 4m, 10m, 0m, null, UtcOffsetMinutes: 180), ids.UserId);

        Assert.Contains("B0020605912359", beforeMidnight.Value!.Bags.Select(x => x.Barcode));
        Assert.Equal("B0010705910001", Assert.Single(afterMidnight.Value!.Bags).Barcode);
    }

    [Fact]
    public async Task A_bag_is_found_by_its_code()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "BGC3");
        var run = await FinishedRunAsync(db, ids, "BGC3");
        var clock = new TestClock(new DateTimeOffset(2091, 7, 8, 9, 0, 0, TimeSpan.Zero));

        var counted = await ServiceAt(db, clock).SaveTestReportAsync(
            run.Id, new SaveThermoTestRequest(1, 4m, 10m, 0m, null, UtcOffsetMinutes: 180), ids.UserId);
        var bag = Assert.Single(counted.Value!.Bags);

        // Typed in lower case off a torn label, it is still the same bag.
        var found = await new BarcodeService(db, clock).LookupAsync(bag.Barcode.ToLowerInvariant());

        Assert.True(found.Value!.Found);
        Assert.Equal("Bag", found.Value.ObjectType);
        Assert.Equal(bag.Id, found.Value.ObjectId);
    }

    [Fact]
    public async Task A_time_zone_that_does_not_exist_is_refused()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "BGC4");
        var run = await FinishedRunAsync(db, ids, "BGC4");

        var counted = await NewService(db).SaveTestReportAsync(
            run.Id, new SaveThermoTestRequest(1, 4m, 10m, 0m, null, UtcOffsetMinutes: 20 * 60), ids.UserId);

        Assert.False(counted.IsSuccess);
        Assert.Empty(await db.ProducedBags.Where(b => b.ThermoProductionId == run.Id).ToListAsync());
    }

    // ---------- corrections (section 19.27) ----------

    private static async Task<ThermoRunDto> CountedAsync(
        ColorsDbContext db, FactoryData.Ids ids, string suffix, int bags)
    {
        var run = await FinishedRunAsync(db, ids, suffix);
        var counted = await NewService(db).SaveTestReportAsync(
            run.Id, new SaveThermoTestRequest(bags, 4m, 10m, 0m, null), ids.UserId);
        Assert.True(counted.IsSuccess, counted.Message);
        return counted.Value!;
    }

    [Fact]
    public async Task A_count_put_up_makes_the_missing_bags()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX1");
        var run = await CountedAsync(db, ids, "CRX1", 3);

        var corrected = await NewService(db).CorrectTestReportAsync(
            run.Id, new CorrectThermoTestRequest(5, 4.5m, 11m, 0m, null, "Two bags were missed"), ids.UserId);

        Assert.True(corrected.IsSuccess, corrected.Message);
        var report = corrected.Value!.TestReport!;
        Assert.Equal(5, report.BagCount);
        Assert.Equal(5 * (run.TestReport!.PieceCount / 3), report.PieceCount);
        Assert.Equal("Two bags were missed", report.CorrectionReason);
        Assert.Equal(5, corrected.Value.Bags.Count);
        Assert.Equal(5, corrected.Value.Bags.Select(b => b.Barcode).Distinct().Count());
        // The weight follows the correction on every bag, the old ones too.
        Assert.All(corrected.Value.Bags, b => Assert.Equal(11m, b.Weight));
    }

    [Fact]
    public async Task A_count_put_down_cancels_the_extra_bags_and_their_labels()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX2");
        var run = await CountedAsync(db, ids, "CRX2", 5);

        var corrected = await NewService(db).CorrectTestReportAsync(
            run.Id, new CorrectThermoTestRequest(3, 4m, 10m, 0m, null, "Typed 5 for 3"), ids.UserId);

        Assert.True(corrected.IsSuccess, corrected.Message);
        Assert.Equal(3, corrected.Value!.Bags.Count);

        // The two newest went, and their labels no longer scan.
        var gone = run.Bags.OrderBy(b => b.Id).TakeLast(2).ToList();
        foreach (var bag in gone)
        {
            Assert.Equal(ProducedBagStatus.Cancelled, (await db.ProducedBags.AsNoTracking().SingleAsync(b => b.Id == bag.Id)).Status);
            var found = await new BarcodeService(db, TimeProvider.System).LookupAsync(bag.Barcode);
            Assert.False(found.Value!.IsActive);
        }
    }

    [Fact]
    public async Task A_count_cannot_be_put_down_past_the_bags_already_on_pallets()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX3");
        var run = await CountedAsync(db, ids, "CRX3", 2);
        var pallets = new PalletService(
            db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var pallet = (await pallets.StartPalletAsync(new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId)).Value!;
        foreach (var bag in run.Bags)
        {
            await pallets.ScanBagAsync(pallet.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId);
        }

        var corrected = await NewService(db).CorrectTestReportAsync(
            run.Id, new CorrectThermoTestRequest(1, 4m, 10m, 0m, null, "One too many"), ids.UserId);

        Assert.Equal("thermo.correctionBagsOnPallets", corrected.MessageCode);
    }

    [Fact]
    public async Task A_correction_needs_a_reason()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX4");
        var run = await CountedAsync(db, ids, "CRX4", 2);

        var corrected = await NewService(db).CorrectTestReportAsync(
            run.Id, new CorrectThermoTestRequest(3, 4m, 10m, 0m, null, "  "), ids.UserId);

        Assert.Equal("correction.reasonRequired", corrected.MessageCode);
    }

    [Fact]
    public async Task A_wrong_start_puts_the_roll_back_in_stock_and_says_why_in_the_log()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX5");
        var roll = await AvailableRollAsync(db, ids, "CRX5");
        var service = NewService(db);
        var run = await StartAsync(service, ids, roll);

        var undone = await service.UndoStartAsync(run.Id, new UndoThermoStartRequest("Scanned the wrong roll"), ids.UserId);

        Assert.True(undone.IsSuccess, undone.Message);
        Assert.Equal(RollStatus.Available, (await db.Rolls.AsNoTracking().SingleAsync(r => r.Id == roll.Id)).Status);
        Assert.False(await db.ThermoProductions.AnyAsync(p => p.Id == run.Id));
        Assert.True(await db.AuditEntries.AnyAsync(
            a => a.ObjectType == "Roll" && a.ObjectId == roll.Id && a.Details!.Contains("Scanned the wrong roll")));

        // The product named as it went in was part of the mistake: it goes too, so the roll
        // is asked for its product again rather than stuck with the wrong one.
        Assert.Null((await db.Rolls.AsNoTracking().SingleAsync(r => r.Id == roll.Id)).ProductId);

        var unnamed = await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null), ids.UserId);
        Assert.Equal("thermo.noProductForShift", unnamed.MessageCode);

        // And it may go in again, the right way, as the product the thermo is making.
        await service.SetLineProductAsync(
            ids.ThermoShiftLineId, new SetThermoProductRequest(ids.NormalProductId), ids.UserId);
        Assert.True((await service.StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null),
            ids.UserId)).IsSuccess);
    }

    [Fact]
    public async Task A_wrong_start_of_a_roll_already_formed_keeps_its_product()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "WRS1");
        var roll = await AvailableRollAsync(db, ids, "WRS1");
        var service = NewService(db);

        // Formed once and taken out unfinished: bags of its product exist.
        var first = await StartAsync(service, ids, roll);
        await service.LeaveUnfinishedAsync(first.Id, new LeaveRunUnfinishedRequest("Mould jammed"));

        var second = await StartAsync(service, ids, roll);
        var undone = await service.UndoStartAsync(second.Id, new UndoThermoStartRequest("Wrong roll"), ids.UserId);

        Assert.True(undone.IsSuccess, undone.Message);
        var after = await db.Rolls.AsNoTracking().SingleAsync(r => r.Id == roll.Id);
        Assert.Equal(RollStatus.NotCompleted, after.Status);
        Assert.Equal(ids.NormalProductId, after.ProductId);
    }

    [Fact]
    public async Task A_roll_taken_out_is_not_a_wrong_start()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX6");
        var run = await FinishedRunAsync(db, ids, "CRX6");

        var undone = await NewService(db).UndoStartAsync(run.Id, new UndoThermoStartRequest("Wrong roll"), ids.UserId);

        Assert.Equal("thermo.undoOnlyInMachine", undone.MessageCode);
    }

    [Fact]
    public async Task A_bag_off_a_pallet_can_be_marked_defective_and_then_goes_on_none()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX7");
        var run = await CountedAsync(db, ids, "CRX7", 2);
        var bag = run.Bags[0];

        var marked = await NewService(db).MarkBagDefectiveAsync(bag.Id, new MarkBagDefectiveRequest("Torn"), ids.UserId);
        Assert.True(marked.IsSuccess, marked.Message);
        Assert.Equal(ProducedBagStatus.Defective.ToString(), marked.Value!.Status);

        var pallets = new PalletService(
            db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var pallet = (await pallets.StartPalletAsync(new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId)).Value!;
        var scanned = await pallets.ScanBagAsync(pallet.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId);
        Assert.False(scanned.IsSuccess);

        // Marked once is marked: a second time is refused.
        var again = await NewService(db).MarkBagDefectiveAsync(bag.Id, new MarkBagDefectiveRequest("Torn"), ids.UserId);
        Assert.Equal("bag.notAvailable", again.MessageCode);
    }

    [Fact]
    public async Task A_roll_logged_by_mistake_is_cancelled_and_kept_out_of_everything()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX8");
        var roll = await AvailableRollAsync(db, ids, "CRX8");
        var production = NewProduction(db);

        var cancelled = await production.CancelRollAsync(roll.Id, new RemoveRollRequest("Logged twice"), ids.UserId);

        Assert.True(cancelled.IsSuccess, cancelled.Message);
        Assert.Equal(RollStatus.Cancelled.ToString(), cancelled.Value!.Status);
        Assert.Equal("Logged twice", cancelled.Value.RemovalReason);

        // Nothing more is done to it, and the thermo will not take it.
        var measured = await production.MeasureRollAsync(roll.Id, new MeasureRollRequest(90m, 1000m), ids.UserId);
        Assert.Equal("roll.wasCancelled", measured.MessageCode);
        var started = await NewService(db).StartRunAsync(
            new StartThermoRunRequest(roll.Barcode, null, ids.ThermoShiftLineId, null, null), ids.UserId);
        Assert.False(started.IsSuccess);

        // And the extruder's report does not count it.
        var report = await new Colors.Infrastructure.Services.Reports.ExtruderShiftReportService(db)
            .GetAsync(ids.ShiftReportId);
        Assert.DoesNotContain(report.Value!.Rolls, r => r.RollCode == roll.RollCode);
    }

    [Fact]
    public async Task A_roll_that_has_been_in_the_thermo_is_scrapped_not_cancelled()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "CRX9");
        var roll = await AvailableRollAsync(db, ids, "CRX9");
        var service = NewService(db);
        var run = await StartAsync(service, ids, roll);
        await service.LeaveUnfinishedAsync(run.Id, new LeaveRunUnfinishedRequest("Mould cracked"));

        var production = NewProduction(db);
        var cancelled = await production.CancelRollAsync(roll.Id, new RemoveRollRequest("Bad"), ids.UserId);
        Assert.Equal("roll.cannotCancel", cancelled.MessageCode);

        var scrapped = await production.ScrapRollAsync(roll.Id, new RemoveRollRequest("Holes all through it"), ids.UserId);
        Assert.True(scrapped.IsSuccess, scrapped.Message);
        Assert.Equal(RollStatus.Scrapped.ToString(), scrapped.Value!.Status);
    }

    // ---------- tracing a label shows everything behind it ----------

    [Fact]
    public async Task Tracing_a_roll_shows_its_run_its_correction_and_the_bags_it_cancelled()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "TRC1");
        var run = await CountedAsync(db, ids, "TRC1", 3);
        await NewService(db).CorrectTestReportAsync(
            run.Id, new CorrectThermoTestRequest(2, 4m, 10m, 0m, null, "Typed 3 for 2"), ids.UserId);

        var trace = await new TraceService(db).GetAsync(run.RollBarcode);

        Assert.True(trace.IsSuccess, trace.Message);
        var formed = Assert.Single(trace.Value!.Runs);
        Assert.Equal(run.StartedAt, formed.StartedAt);
        Assert.NotNull(formed.FinishedAt);
        Assert.Equal("Typed 3 for 2", formed.CorrectionReason);
        Assert.NotNull(formed.CountedAt);
        Assert.NotNull(trace.Value.Roll!.Test);

        // The cancelled bag no longer scans anywhere else, but the trace still names it.
        Assert.Equal(3, trace.Value.Bags.Count);
        var cancelled = Assert.Single(trace.Value.Bags, b => b.Status == "Cancelled");
        Assert.False(string.IsNullOrEmpty(cancelled.Barcode));
        Assert.Equal("Typed 3 for 2", cancelled.RemovalReason);
    }

    [Fact]
    public async Task Tracing_a_bag_shows_its_code_and_every_pallet_it_has_been_on()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "TRC2");
        var run = await CountedAsync(db, ids, "TRC2", 1);
        var bag = run.Bags[0];
        var pallets = new PalletService(
            db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

        var first = (await pallets.StartPalletAsync(new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId)).Value!;
        var onFirst = await pallets.ScanBagAsync(first.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId);
        await pallets.ReverseAssignmentAsync(
            onFirst.Value!.Bags[0].AssignmentId, new ReverseAssignmentRequest("Wrong pallet"), ids.UserId);
        var second = (await pallets.StartPalletAsync(new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId)).Value!;
        await pallets.ScanBagAsync(second.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId);

        var trace = await new TraceService(db).GetAsync(bag.Barcode);

        Assert.True(trace.IsSuccess, trace.Message);
        Assert.False(string.IsNullOrEmpty(trace.Value!.Bag!.ProductCode));
        Assert.Equal(second.PalletNumber, trace.Value.Bag.PalletNumber);
        Assert.Equal(2, trace.Value.PalletHistory.Count);
        Assert.Equal("Wrong pallet", trace.Value.PalletHistory[0].ReversalReason);
        Assert.Null(trace.Value.PalletHistory[1].ReversedAt);
        Assert.NotNull(trace.Value.Thermo);
    }
}
