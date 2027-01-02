using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Application.Features.Pallets;
using Colors.Application.Features.Production;
using Colors.Application.Features.Thermo;
using Colors.Domain.Constants;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.Pallets;
using Colors.Infrastructure.Services.Production;
using Colors.Infrastructure.Services.Thermo;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// Pallets — the first bag decides what the pallet is (specification section 10).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class PalletTests(DatabaseFixture fixture)
{
    private static PalletService NewService(ColorsDbContext db) =>
        new(db,
            new BarcodeService(db, TimeProvider.System),
            TimeProvider.System);

    /// <summary>
    /// A run of bags, built the long way through the real services — roll, measure,
    /// form, count — because that is the only way bags exist at all.
    /// </summary>
    private static async Task<IReadOnlyList<ProducedBagDto>> BagsAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        string suffix,
        int bagCount,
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

        var production = new ProductionService(
            db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var thermo = new ThermoService(
            db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

        var roll = await production.LogRollAsync(
            db, new CreateRollRequest(
                ids.ShiftLineId,
                family.Versions[0].Id,
                colour.Id,
                family.IsAbsorbent ? ids.AbsorbentProductId : ids.NormalProductId,
                null,
                null),
            ids.UserId);

        await production.MeasureRollAsync(roll.Value!.Id, new MeasureRollRequest(95m, 1200m), ids.UserId);
        await RollTesting.TestFullyAsync(db, roll.Value!.Id, ids.UserId, family.IsAbsorbent);

        var run = await thermo.StartRunAsync(
            new StartThermoRunRequest(null, roll.Value.Id, ids.ThermoShiftLineId, null, null),
            ids.UserId);
        Assert.True(run.IsSuccess, run.Message);

        await thermo.FinishRunAsync(
            run.Value!.Id, new FinishThermoRunRequest(run.Value.StartedAt.AddMinutes(45)));

        var counted = await thermo.SaveTestReportAsync(
            run.Value.Id,
            new SaveThermoTestRequest(bagCount, 4m, 10m, absorbent ? 12.5m : 0m, null),
            ids.UserId);

        Assert.True(counted.IsSuccess, counted.Message);
        return counted.Value!.Bags;
    }

    private static async Task<PalletDto> PalletAsync(ColorsDbContext db, FactoryData.Ids ids)
    {
        var started = await NewService(db).StartPalletAsync(
            new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId);

        Assert.True(started.IsSuccess, started.Message);
        return started.Value!;
    }

    [Fact]
    public async Task A_new_pallet_is_empty_and_has_no_colour_or_product()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL1");
        var pallet = await PalletAsync(db, ids);

        Assert.Equal(PalletStatus.Empty.ToString(), pallet.Status);
        Assert.Null(pallet.ColorId);
        Assert.Null(pallet.ProductId);
        Assert.Equal(0, pallet.BagCount);

        // Its code from the start: the code is its name everywhere (section 19.42).
        Assert.StartsWith("P", pallet.Barcode);
    }

    [Fact]
    public async Task The_first_bag_gives_the_pallet_its_colour_and_product()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL2");
        var bags = await BagsAsync(db, ids, "PAL2", 3);
        var pallet = await PalletAsync(db, ids);

        // The factory's own words: "when the pallet is empty, the pallet will take the
        // first scanned bag's characteristics."
        var scanned = await NewService(db).ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        Assert.True(scanned.IsSuccess, scanned.Message);
        Assert.Equal(bags[0].ColorName, scanned.Value!.ColorName);
        Assert.Equal(bags[0].ProductName, scanned.Value.ProductName);
        Assert.Equal(PalletStatus.Opened.ToString(), scanned.Value.Status);
        Assert.Equal(1, scanned.Value.BagCount);
    }

    [Fact]
    public async Task A_bag_of_another_product_is_refused()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL3");
        var normal = await BagsAsync(db, ids, "PAL3a", 2);
        var absorbent = await BagsAsync(db, ids, "PAL3b", 2, absorbent: true);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(normal[0].Barcode, null), ids.UserId);

        // Same mould, different material — so a different product, and a different pallet.
        var wrong = await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(absorbent[0].Barcode, null), ids.UserId);

        Assert.False(wrong.IsSuccess);
        Assert.Contains("different pallet", wrong.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_pallet_completes_at_the_products_own_figure()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL4");

        // The Big Plate product completes a pallet at 15.
        var bags = await BagsAsync(db, ids, "PAL4", 16);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        PalletDto? latest = null;
        for (var i = 0; i < 15; i++)
        {
            var scanned = await service.ScanBagAsync(
                pallet.Id, new ScanBagRequest(bags[i].Barcode, null), ids.UserId);
            Assert.True(scanned.IsSuccess, scanned.Message);
            latest = scanned.Value;
        }

        Assert.Equal(15, latest!.Capacity);
        Assert.Equal(15, latest.BagCount);
        Assert.Equal(PalletStatus.Completed.ToString(), latest.Status);
        Assert.NotNull(latest.CompletedAt);

        // Full means full — the sixteenth bag needs a new pallet.
        var late = await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[15].Barcode, null), ids.UserId);

        Assert.False(late.IsSuccess);
        Assert.Contains("full", late.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_counts_are_worked_out_from_the_bags()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL5");
        var bags = await BagsAsync(db, ids, "PAL5", 3);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        foreach (var bag in bags.Take(3))
        {
            await service.ScanBagAsync(
                pallet.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId);
        }

        var loaded = await service.GetPalletAsync(pallet.Id);

        // Three bags of 500 plates at 10 kg each. Nothing stored, all counted.
        Assert.Equal(3, loaded.Value!.BagCount);
        Assert.Equal(1500, loaded.Value.PieceCount);
        Assert.Equal(30m, loaded.Value.Weight);
    }

    [Fact]
    public async Task A_bag_cannot_go_on_two_pallets()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL6");
        var bags = await BagsAsync(db, ids, "PAL6", 2);
        var first = await PalletAsync(db, ids);
        var second = await PalletAsync(db, ids);
        var service = NewService(db);

        await service.ScanBagAsync(
            first.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        var again = await service.ScanBagAsync(
            second.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        Assert.False(again.IsSuccess);

        // The refusal names the pallet by its code — never its number, which nobody sees —
        // so nobody walks the line looking for it (section 19.42).
        Assert.Contains(first.Barcode, again.Message!, StringComparison.Ordinal);
        Assert.DoesNotContain($"pallet {first.PalletNumber}.", again.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Taking_a_bag_off_sends_it_back_and_keeps_the_scan()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL7");
        var bags = await BagsAsync(db, ids, "PAL7", 2);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        var scanned = await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        var assignmentId = scanned.Value!.Bags[0].AssignmentId;

        var reversed = await service.ReverseAssignmentAsync(
            assignmentId, new ReverseAssignmentRequest("Scanned onto the wrong pallet"), ids.UserId);

        Assert.True(reversed.IsSuccess, reversed.Message);

        // Off the pallet's count, but still in its history with the reason.
        Assert.Equal(0, reversed.Value!.BagCount);
        Assert.Single(reversed.Value.Bags);
        Assert.False(reversed.Value.Bags[0].IsActive);
        Assert.Equal("Scanned onto the wrong pallet", reversed.Value.Bags[0].ReversalReason);
        Assert.NotNull(reversed.Value.Bags[0].ReversedByName);

        var bag = await db.ProducedBags.AsNoTracking().FirstAsync(b => b.Id == bags[0].Id);
        Assert.Equal(ProducedBagStatus.Available, bag.Status);
    }

    [Fact]
    public async Task A_bag_taken_off_can_go_on_the_right_pallet()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL8");
        var bags = await BagsAsync(db, ids, "PAL8", 2);
        var wrong = await PalletAsync(db, ids);
        var right = await PalletAsync(db, ids);
        var service = NewService(db);

        var scanned = await service.ScanBagAsync(
            wrong.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        await service.ReverseAssignmentAsync(
            scanned.Value!.Bags[0].AssignmentId,
            new ReverseAssignmentRequest("Wrong pallet"),
            ids.UserId);

        // This is what the partial unique index buys. A plain one would refuse the
        // second row for ever and the bag could never be packed at all.
        var moved = await service.ScanBagAsync(
            right.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        Assert.True(moved.IsSuccess, moved.Message);
        Assert.Equal(1, moved.Value!.BagCount);
    }

    [Fact]
    public async Task Taking_a_bag_off_a_full_pallet_opens_it_again()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL9");
        var bags = await BagsAsync(db, ids, "PAL9", 15);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        PalletDto? latest = null;
        foreach (var bag in bags)
        {
            latest = (await service.ScanBagAsync(
                pallet.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId)).Value;
        }

        Assert.Equal(PalletStatus.Completed.ToString(), latest!.Status);

        var reversed = await service.ReverseAssignmentAsync(
            latest.Bags[0].AssignmentId,
            new ReverseAssignmentRequest("Torn bag"),
            ids.UserId);

        // Fourteen bags is not a full pallet, so it is open again and can take another.
        Assert.Equal(PalletStatus.Opened.ToString(), reversed.Value!.Status);
        Assert.Null(reversed.Value.CompletedAt);
        Assert.Equal(14, reversed.Value.BagCount);
    }

    [Fact]
    public async Task A_reversal_needs_a_reason()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL10");
        var bags = await BagsAsync(db, ids, "PAL10", 2);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        var scanned = await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        var reversed = await service.ReverseAssignmentAsync(
            scanned.Value!.Bags[0].AssignmentId,
            new ReverseAssignmentRequest("   "),
            ids.UserId);

        Assert.False(reversed.IsSuccess);
    }

    [Fact]
    public async Task A_bag_cannot_be_taken_off_twice()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL11");
        var bags = await BagsAsync(db, ids, "PAL11", 2);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        var scanned = await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);
        var id = scanned.Value!.Bags[0].AssignmentId;

        await service.ReverseAssignmentAsync(id, new ReverseAssignmentRequest("First"), ids.UserId);
        var again = await service.ReverseAssignmentAsync(
            id, new ReverseAssignmentRequest("Second"), ids.UserId);

        Assert.False(again.IsSuccess);
    }

    [Fact]
    public async Task A_pallet_cannot_be_built_on_a_line_that_makes_no_bags()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL12");

        var pallet = await NewService(db).StartPalletAsync(
            new StartPalletRequest(ids.ShiftLineId, null), ids.UserId);

        Assert.False(pallet.IsSuccess);
        Assert.Contains("does not make bags", pallet.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_pallet_cannot_be_started_on_a_closed_shift()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL13");

        var report = await db.ShiftReports.FirstAsync(r => r.Id == ids.ShiftReportId);
        report.Status = ShiftReportStatus.Closed;
        await db.SaveChangesAsync();

        var pallet = await NewService(db).StartPalletAsync(
            new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId);

        Assert.False(pallet.IsSuccess);
    }

    [Fact]
    public async Task An_open_pallet_is_only_offered_bags_it_can_take()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL14");
        var normal = await BagsAsync(db, ids, "PAL14a", 2);
        var absorbent = await BagsAsync(db, ids, "PAL14b", 2, absorbent: true);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        // Empty, so anything goes.
        var before = await service.GetAvailableBagsAsync(pallet.Id);
        Assert.Contains(before, b => b.Id == normal[0].Id);
        Assert.Contains(before, b => b.Id == absorbent[0].Id);

        await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(normal[0].Barcode, null), ids.UserId);

        // Now fixed — offering the rest would only be offering a refusal.
        var after = await service.GetAvailableBagsAsync(pallet.Id);
        Assert.Contains(after, b => b.Id == normal[1].Id);
        Assert.DoesNotContain(after, b => b.Id == absorbent[0].Id);
    }

    [Fact]
    public async Task A_packed_bag_leaves_the_available_list()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL15");
        var bags = await BagsAsync(db, ids, "PAL15", 2);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        Assert.Contains(await service.GetAvailableBagsAsync(), b => b.Id == bags[0].Id);

        await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        Assert.DoesNotContain(await service.GetAvailableBagsAsync(), b => b.Id == bags[0].Id);
    }

    [Fact]
    public async Task A_label_from_another_factory_is_refused()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL16");
        var pallet = await PalletAsync(db, ids);

        var scanned = await NewService(db).ScanBagAsync(
            pallet.Id, new ScanBagRequest("B999999", null), ids.UserId);

        Assert.False(scanned.IsSuccess);
    }

    [Fact]
    public async Task A_pallet_label_scanned_into_the_bag_box_is_refused()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL17");
        var (part, _) = await PartPalletAsync(db, ids, "PAL17", 1, 1);
        var closed = (await NewService(db).ClosePalletAsync(part.Id, new ClosePalletRequest(), ids.UserId)).Value!;
        var pallet = await PalletAsync(db, ids);

        // The barcode table knows the difference, so this is an answer rather than a
        // failed search (specification section 12).
        var scanned = await NewService(db).ScanBagAsync(
            pallet.Id, new ScanBagRequest(closed.Barcode, null), ids.UserId);

        Assert.False(scanned.IsSuccess);
        Assert.Contains("not a bag", scanned.Message!, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The wooden pallet material and how many of them the store holds.</summary>
    private static async Task<(int Id, decimal InStock)> WoodAsync(ColorsDbContext db)
    {
        var wood = await db.Materials.FirstAsync(
            m => m.CountedAs == CountedPackaging.WoodenPallet);

        var inStock = await db.MaterialInventory
            .Where(i => i.MaterialId == wood.Id)
            .Select(i => i.CurrentQuantity)
            .FirstOrDefaultAsync();

        return (wood.Id, inStock);
    }

    /// <summary>
    /// Leaves exactly <paramref name="quantity"/> empty wooden pallets in the store. The
    /// suite shares one database and every factory receives a hundred; nothing is put back
    /// afterwards — the next factory receives its own hundred.
    /// </summary>
    private static async Task SetWoodStockAsync(
        ColorsDbContext db, FactoryData.Ids ids, decimal quantity)
    {
        var wood = await WoodAsync(db);
        var difference = quantity - wood.InStock;

        if (difference == 0)
        {
            return;
        }

        var posted = await new StockLedger(db, TimeProvider.System).PostAsync(
            wood.Id,
            difference > 0 ? MovementTypeNames.Receive : MovementTypeNames.Issue,
            Math.Abs(difference),
            ids.UserId,
            "Setting up the test");

        Assert.True(posted.IsSuccess, posted.Message);
    }

    [Fact]
    public async Task Starting_a_pallet_leaves_the_store_alone()
    {
        // The wooden pallets go out on a packing ticket from Inventory Manager - P, with the
        // rest of the line's packing (section 19.38). Taking one again as each pallet starts
        // would count it twice — so starting one moves nothing, even with the store empty.
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL19");
        await SetWoodStockAsync(db, ids, 0m);

        var started = await NewService(db).StartPalletAsync(
            new StartPalletRequest(ids.ThermoShiftLineId, null), ids.UserId);

        Assert.True(started.IsSuccess, started.Message);
        Assert.Equal(0m, (await WoodAsync(db)).InStock);
    }

    [Fact]
    public async Task Cancelling_an_empty_pallet_moves_nothing_in_the_store()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL22");
        var service = NewService(db);

        var before = (await WoodAsync(db)).InStock;
        var pallet = await PalletAsync(db, ids);

        var cancelled = await service.CancelPalletAsync(
            pallet.Id, new CancelPalletRequest("Started on the wrong line"), ids.UserId);

        Assert.True(cancelled.IsSuccess, cancelled.Message);
        Assert.Equal(PalletStatus.Cancelled.ToString(), cancelled.Value!.Status);
        Assert.False(cancelled.Value.IsOpen);
        Assert.Equal("Started on the wrong line", cancelled.Value.CancellationReason);
        Assert.NotNull(cancelled.Value.CancelledByName);

        // Its wood came on a packing ticket, and comes back on that ticket if unused — so
        // cancelling the pallet leaves the store exactly where it was (section 19.38).
        Assert.Equal(before, (await WoodAsync(db)).InStock);
    }

    [Fact]
    public async Task An_empty_pallet_can_be_cancelled_after_its_shift_closed()
    {
        // Started by mistake and only noticed later: it changes no figure of the shift,
        // so the closed shift does not keep it on the list for ever (section 19.40).
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL22B");
        var pallet = await PalletAsync(db, ids);

        var report = await db.ShiftReports.FirstAsync(r => r.Id == ids.ShiftReportId);
        report.Status = ShiftReportStatus.Closed;
        await db.SaveChangesAsync();

        var cancelled = await NewService(db).CancelPalletAsync(
            pallet.Id, new CancelPalletRequest("Started by mistake"), ids.UserId);

        Assert.True(cancelled.IsSuccess, cancelled.Message);
        Assert.Equal(PalletStatus.Cancelled.ToString(), cancelled.Value!.Status);
    }

    [Fact]
    public async Task A_pallet_with_bags_on_it_cannot_be_cancelled()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL23");
        var bags = await BagsAsync(db, ids, "PAL23", 2);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        var before = (await WoodAsync(db)).InStock;

        var cancelled = await service.CancelPalletAsync(
            pallet.Id, new CancelPalletRequest("Changed my mind"), ids.UserId);

        // The wood is under the bags. Taking the bags off is the way back.
        Assert.False(cancelled.IsSuccess);
        Assert.Contains("bags on it", cancelled.Message!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, (await WoodAsync(db)).InStock);
    }

    [Fact]
    public async Task Cancelling_needs_a_reason_and_only_happens_once()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL24");
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        var blank = await service.CancelPalletAsync(
            pallet.Id, new CancelPalletRequest("   "), ids.UserId);
        Assert.False(blank.IsSuccess);

        var first = await service.CancelPalletAsync(
            pallet.Id, new CancelPalletRequest("Started by mistake"), ids.UserId);
        Assert.True(first.IsSuccess, first.Message);

        var before = (await WoodAsync(db)).InStock;

        // Twice would hand the store a pallet of wood that never existed.
        var again = await service.CancelPalletAsync(
            pallet.Id, new CancelPalletRequest("Again"), ids.UserId);

        Assert.False(again.IsSuccess);
        Assert.Equal(before, (await WoodAsync(db)).InStock);
    }

    [Fact]
    public async Task A_bag_cannot_go_on_a_cancelled_pallet()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL25");
        var bags = await BagsAsync(db, ids, "PAL25", 2);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        await service.CancelPalletAsync(
            pallet.Id, new CancelPalletRequest("Started by mistake"), ids.UserId);

        var scanned = await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        Assert.False(scanned.IsSuccess);
        Assert.Contains("was cancelled", scanned.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_database_refuses_a_second_live_assignment_for_one_bag()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAL18");
        var bags = await BagsAsync(db, ids, "PAL18", 2);
        var first = await PalletAsync(db, ids);
        var second = await PalletAsync(db, ids);

        await NewService(db).ScanBagAsync(
            first.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        // Straight to the table, past every check in the service. Two tablets can scan
        // the same bag in the same moment, so this index is the only real guard.
        var duplicate = () => db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "BagPalletAssignments"
                 ("ProducedBagId", "WoodenPalletId", "AssignedByUserId", "AssignedAt")
             VALUES ({bags[0].Id}, {second.Id}, {ids.UserId}, NOW())
             """);

        await Assert.ThrowsAsync<Npgsql.PostgresException>(duplicate);
    }

    // ----------------------------------------------------------------- dispatch
    //
    // Sending a finished pallet out of the factory (specification section 10). Until
    // this existed the Shipped state was defined and unreachable.

    /// <summary>A pallet filled to its product's own figure, ready to go.</summary>
    private static async Task<PalletDto> CompletedPalletAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        string suffix)
    {
        var bags = await BagsAsync(db, ids, suffix, 15);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        PalletDto? latest = null;
        foreach (var bag in bags)
        {
            var scanned = await service.ScanBagAsync(
                pallet.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId);
            Assert.True(scanned.IsSuccess, scanned.Message);
            latest = scanned.Value;
        }

        Assert.Equal(PalletStatus.Completed.ToString(), latest!.Status);
        return latest;
    }

    [Fact]
    public async Task A_finished_pallet_can_be_shipped()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP1");
        var pallet = await CompletedPalletAsync(db, ids, "SHIP1");

        var shipped = await NewService(db).ShipPalletAsync(
            new ShipPalletRequest(pallet.Barcode, null), ids.UserId);

        Assert.True(shipped.IsSuccess, shipped.Message);
        Assert.Equal(PalletStatus.Shipped.ToString(), shipped.Value!.Status);
        Assert.NotNull(shipped.Value.ShippedAt);

        // Who released it is recorded, exactly as who cancelled one is.
        Assert.NotNull(shipped.Value.ShippedByName);

        // The bags are still on it. Shipping moves the pallet, it does not empty it.
        Assert.Equal(15, shipped.Value.BagCount);
    }

    [Fact]
    public async Task A_pallet_still_being_filled_cannot_be_shipped()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP2");
        var bags = await BagsAsync(db, ids, "SHIP2", 2);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        // Chosen off the list: a pallet still being filled has no code to scan yet.
        var shipped = await service.ShipPalletAsync(
            new ShipPalletRequest(null, pallet.Id), ids.UserId);

        Assert.False(shipped.IsSuccess);
        Assert.Equal("pallet.notFinished", shipped.MessageCode);
    }

    [Fact]
    public async Task A_pallet_cannot_be_shipped_twice()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP3");
        var pallet = await CompletedPalletAsync(db, ids, "SHIP3");
        var service = NewService(db);

        var first = await service.ShipPalletAsync(
            new ShipPalletRequest(pallet.Barcode, null), ids.UserId);
        Assert.True(first.IsSuccess, first.Message);

        var second = await service.ShipPalletAsync(
            new ShipPalletRequest(pallet.Barcode, null), ids.UserId);

        Assert.False(second.IsSuccess);
        Assert.Contains("already gone", second.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_cancelled_pallet_cannot_be_shipped()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP4");
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        var cancelled = await service.CancelPalletAsync(
            pallet.Id, new CancelPalletRequest("Started on the wrong line."), ids.UserId);
        Assert.True(cancelled.IsSuccess, cancelled.Message);

        var shipped = await service.ShipPalletAsync(
            new ShipPalletRequest(null, pallet.Id), ids.UserId);

        Assert.False(shipped.IsSuccess);
        Assert.Contains("cancelled", shipped.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_shipped_pallet_leaves_the_stock_list()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP5");
        var pallet = await CompletedPalletAsync(db, ids, "SHIP5");
        var service = NewService(db);

        var before = await service.GetPalletsInStockAsync();
        Assert.Contains(before, p => p.Id == pallet.Id);

        await service.ShipPalletAsync(new ShipPalletRequest(pallet.Barcode, null), ids.UserId);

        var after = await service.GetPalletsInStockAsync();
        Assert.DoesNotContain(after, p => p.Id == pallet.Id);
    }

    [Fact]
    public async Task A_pallet_still_being_filled_is_not_in_the_stock_list()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP6");
        var bags = await BagsAsync(db, ids, "SHIP6", 2);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        // Stock is what is finished and still here. A pallet being built is neither.
        var stock = await service.GetPalletsInStockAsync();
        Assert.DoesNotContain(stock, p => p.Id == pallet.Id);
    }

    [Fact]
    public async Task Un_shipping_brings_the_pallet_back_with_a_reason()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP7");
        var pallet = await CompletedPalletAsync(db, ids, "SHIP7");
        var service = NewService(db);

        await service.ShipPalletAsync(new ShipPalletRequest(pallet.Barcode, null), ids.UserId);

        var back = await service.ReverseShipmentAsync(
            pallet.Id, new ReverseShipmentRequest("Scanned the wrong pallet at the lorry."),
            ids.UserId);

        Assert.True(back.IsSuccess, back.Message);

        // It is what it was the moment before: finished, and standing in the factory.
        Assert.Equal(PalletStatus.Completed.ToString(), back.Value!.Status);
        Assert.Null(back.Value.ShippedAt);
        Assert.Null(back.Value.ShippedByName);

        Assert.NotNull(back.Value.ShippingReversedAt);
        Assert.NotNull(back.Value.ShippingReversedByName);
        Assert.Contains("wrong pallet", back.Value.ShippingReversalReason!, StringComparison.OrdinalIgnoreCase);

        var stock = await service.GetPalletsInStockAsync();
        Assert.Contains(stock, p => p.Id == pallet.Id);
    }

    [Fact]
    public async Task Un_shipping_needs_a_reason()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP8");
        var pallet = await CompletedPalletAsync(db, ids, "SHIP8");
        var service = NewService(db);

        await service.ShipPalletAsync(new ShipPalletRequest(pallet.Barcode, null), ids.UserId);

        var back = await service.ReverseShipmentAsync(
            pallet.Id, new ReverseShipmentRequest("   "), ids.UserId);

        Assert.False(back.IsSuccess);
        Assert.Contains("why", back.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_pallet_that_never_went_cannot_come_back()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP9");
        var pallet = await CompletedPalletAsync(db, ids, "SHIP9");

        var back = await NewService(db).ReverseShipmentAsync(
            pallet.Id, new ReverseShipmentRequest("Nothing to undo."), ids.UserId);

        Assert.False(back.IsSuccess);
        Assert.Contains("not been shipped", back.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Shipping_again_clears_the_record_of_the_mistake()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP10");
        var pallet = await CompletedPalletAsync(db, ids, "SHIP10");
        var service = NewService(db);

        await service.ShipPalletAsync(new ShipPalletRequest(pallet.Barcode, null), ids.UserId);
        await service.ReverseShipmentAsync(
            pallet.Id, new ReverseShipmentRequest("Wrong pallet."), ids.UserId);

        var again = await service.ShipPalletAsync(
            new ShipPalletRequest(pallet.Barcode, null), ids.UserId);

        Assert.True(again.IsSuccess, again.Message);
        Assert.Equal(PalletStatus.Shipped.ToString(), again.Value!.Status);

        // The pallet is standing shipped, so it is not also a pallet that came back.
        // The audit log still carries both events.
        Assert.Null(again.Value.ShippingReversedAt);
        Assert.Null(again.Value.ShippingReversalReason);
    }

    [Fact]
    public async Task A_bag_label_does_not_ship_a_pallet()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP11");
        var bags = await BagsAsync(db, ids, "SHIP11", 1);

        // A bag's label comes back from the lookup successfully, saying it is a bag. If
        // the type were not checked, its id could name a pallet and ship the wrong one.
        var shipped = await NewService(db).ShipPalletAsync(
            new ShipPalletRequest(bags[0].Barcode, null), ids.UserId);

        Assert.False(shipped.IsSuccess);
    }

    [Fact]
    public async Task Shipping_asks_for_something_to_ship()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "SHIP12");

        var shipped = await NewService(db).ShipPalletAsync(
            new ShipPalletRequest(null, null), ids.UserId);

        Assert.False(shipped.IsSuccess);
        Assert.Contains("scan", shipped.Message!, StringComparison.OrdinalIgnoreCase);
    }

    // ---------- closed, not full (section 19.21) ----------

    /// <summary>A pallet holding some bags of a run, not full.</summary>
    private static async Task<(PalletDto Pallet, IReadOnlyList<ProducedBagDto> Bags)> PartPalletAsync(
        ColorsDbContext db,
        FactoryData.Ids ids,
        string suffix,
        int bagsMade,
        int bagsOn)
    {
        var bags = await BagsAsync(db, ids, suffix, bagsMade);
        var pallet = await PalletAsync(db, ids);
        var service = NewService(db);

        PalletDto latest = pallet;
        foreach (var bag in bags.Take(bagsOn))
        {
            var scanned = await service.ScanBagAsync(pallet.Id, new ScanBagRequest(bag.Barcode, null), ids.UserId);
            Assert.True(scanned.IsSuccess, scanned.Message);
            latest = scanned.Value!;
        }

        return (latest, bags);
    }

    [Fact]
    public async Task A_pallet_that_is_not_full_can_be_closed_and_takes_no_more_bags()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCL1");
        var (pallet, bags) = await PartPalletAsync(db, ids, "PCL1", 4, 3);
        var service = NewService(db);

        var closed = await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId);

        Assert.True(closed.IsSuccess, closed.Message);
        Assert.Equal(PalletStatus.ClosedNotFull.ToString(), closed.Value!.Status);
        Assert.False(closed.Value.IsOpen);
        Assert.NotNull(closed.Value.ClosedAt);
        Assert.NotNull(closed.Value.ClosedByName);
        Assert.Equal(3, closed.Value.BagCount);

        var another = await service.ScanBagAsync(pallet.Id, new ScanBagRequest(bags[3].Barcode, null), ids.UserId);
        Assert.Equal("pallet.closedReopenFirst", another.MessageCode);

        // Off the list of pallets being built, onto the list of stock that can leave.
        var beingBuilt = await service.GetPalletsAsync(
            new PalletListFilter(ShiftLineId: ids.ThermoShiftLineId, OpenOnly: true));
        Assert.DoesNotContain(beingBuilt.Items, p => p.Id == pallet.Id);
        Assert.Contains(await service.GetPalletsInStockAsync(), p => p.Id == pallet.Id);
    }

    [Fact]
    public async Task Only_a_pallet_being_built_with_bags_on_it_is_closed()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCL2");
        var service = NewService(db);
        var empty = await PalletAsync(db, ids);

        // An empty one is cancelled instead, and its wood goes back.
        var closedEmpty = await service.ClosePalletAsync(empty.Id, new ClosePalletRequest(), ids.UserId);
        Assert.Equal("pallet.closeEmpty", closedEmpty.MessageCode);

        var (pallet, _) = await PartPalletAsync(db, ids, "PCL2", 2, 2);
        await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId);
        var twice = await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId);
        Assert.Equal("pallet.closeNotBuilding", twice.MessageCode);
    }

    [Fact]
    public async Task A_closed_pallet_can_be_reopened_and_filled()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCL3");
        var (pallet, bags) = await PartPalletAsync(db, ids, "PCL3", 3, 2);
        var service = NewService(db);
        await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId);

        var reopened = await service.ReopenPalletAsync(pallet.Id);
        Assert.True(reopened.IsSuccess, reopened.Message);
        Assert.Equal(PalletStatus.Opened.ToString(), reopened.Value!.Status);
        Assert.Null(reopened.Value.ClosedAt);

        var more = await service.ScanBagAsync(pallet.Id, new ScanBagRequest(bags[2].Barcode, null), ids.UserId);
        Assert.True(more.IsSuccess, more.Message);
        Assert.Equal(3, more.Value!.BagCount);

        var notClosed = await service.ReopenPalletAsync(pallet.Id);
        Assert.Equal("pallet.reopenNotClosed", notClosed.MessageCode);
    }

    [Fact]
    public async Task A_closed_pallet_can_be_dispatched_and_comes_back_closed()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCL4");
        var (pallet, _) = await PartPalletAsync(db, ids, "PCL4", 2, 2);
        var service = NewService(db);

        // Still being built: it may not leave.
        var early = await service.ShipPalletAsync(new ShipPalletRequest(null, pallet.Id), ids.UserId);
        Assert.Equal("pallet.notFinished", early.MessageCode);

        await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId);
        var shipped = await service.ShipPalletAsync(new ShipPalletRequest(null, pallet.Id), ids.UserId);
        Assert.True(shipped.IsSuccess, shipped.Message);
        Assert.Equal(PalletStatus.Shipped.ToString(), shipped.Value!.Status);

        // A wrong dispatch undone puts it back where it stood: closed, not full.
        var back = await service.ReverseShipmentAsync(pallet.Id, new ReverseShipmentRequest("Wrong lorry"), ids.UserId);
        Assert.True(back.IsSuccess, back.Message);
        Assert.Equal(PalletStatus.ClosedNotFull.ToString(), back.Value!.Status);
    }

    [Fact]
    public async Task Taking_a_bag_off_a_closed_pallet_opens_it_again()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCL5");
        var (pallet, _) = await PartPalletAsync(db, ids, "PCL5", 2, 2);
        var service = NewService(db);
        var closed = await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId);

        var reversed = await service.ReverseAssignmentAsync(
            closed.Value!.Bags[0].AssignmentId, new ReverseAssignmentRequest("Torn bag"), ids.UserId);

        Assert.True(reversed.IsSuccess, reversed.Message);
        Assert.Equal(PalletStatus.Opened.ToString(), reversed.Value!.Status);
        Assert.Null(reversed.Value.ClosedAt);
    }

    // ---------- pallet codes (section 19.26) ----------
    // Each test finishes its pallets on a day of its own, far from today, so the day's
    // count is its alone even though every test shares one database.

    private static PalletService ServiceAt(ColorsDbContext db, TimeProvider clock) =>
        new(db, new BarcodeService(db, clock), clock);

    [Fact]
    public async Task A_pallet_is_coded_as_it_starts_with_its_number_that_day_and_the_time()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCO1");

        // 14:58 UTC is 17:58 in the factory, three hours ahead.
        var clock = new TestClock(new DateTimeOffset(2092, 2, 3, 14, 58, 0, TimeSpan.Zero));
        var service = ServiceAt(db, clock);
        var start = new StartPalletRequest(ids.ThermoShiftLineId, null, UtcOffsetMinutes: 180);

        var a = await service.StartPalletAsync(start, ids.UserId);
        var b = await service.StartPalletAsync(start, ids.UserId);

        // Midnight on the factory's clock, where shift B ends, starts the count again.
        clock.Advance(TimeSpan.FromHours(7));
        var c = await service.StartPalletAsync(start, ids.UserId);

        Assert.Equal("P010302921758", a.Value!.Barcode);
        Assert.Equal("P020302921758", b.Value!.Barcode);
        Assert.Equal("P010402920058", c.Value!.Barcode);
    }

    [Fact]
    public async Task A_pallet_keeps_the_code_it_started_with_when_it_fills()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCO2");
        var bags = await BagsAsync(db, ids, "PCO2", 15);
        var clock = new TestClock(new DateTimeOffset(2092, 5, 6, 9, 30, 0, TimeSpan.Zero));
        var service = ServiceAt(db, clock);

        var pallet = (await service.StartPalletAsync(
            new StartPalletRequest(ids.ThermoShiftLineId, null, UtcOffsetMinutes: 180), ids.UserId)).Value!;
        Assert.Equal("P010605921230", pallet.Barcode);

        // Filled two hours later: the time in its code is still the time it was started.
        clock.Advance(TimeSpan.FromHours(2));
        PalletDto latest = pallet;
        foreach (var bag in bags)
        {
            latest = (await service.ScanBagAsync(
                pallet.Id, new ScanBagRequest(bag.Barcode, null, UtcOffsetMinutes: 180), ids.UserId)).Value!;
        }

        Assert.Equal(PalletStatus.Completed.ToString(), latest.Status);
        Assert.Equal("P010605921230", latest.Barcode);
    }

    [Fact]
    public async Task A_pallet_started_before_codes_gets_one_from_its_start_time()
    {
        // A pallet being built when pallets began to be coded as they start has no code.
        // Its next bag gives it one — with the time it was started, not the time of the bag.
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCO5");
        var bags = await BagsAsync(db, ids, "PCO5", 2);
        var clock = new TestClock(new DateTimeOffset(2092, 9, 10, 6, 15, 0, TimeSpan.Zero));
        var service = ServiceAt(db, clock);

        var pallet = (await service.StartPalletAsync(
            new StartPalletRequest(ids.ThermoShiftLineId, null, UtcOffsetMinutes: 180), ids.UserId)).Value!;
        await db.Barcodes
            .Where(b => b.ObjectType == BarcodeObjectType.Pallet && b.ObjectId == pallet.Id)
            .ExecuteDeleteAsync();

        clock.Advance(TimeSpan.FromHours(3));
        var scanned = await service.ScanBagAsync(
            pallet.Id, new ScanBagRequest(bags[0].Barcode, null, UtcOffsetMinutes: 180), ids.UserId);

        // 02: the code taken away above, standing in for "none yet", had used the day's 01.
        Assert.True(scanned.IsSuccess, scanned.Message);
        Assert.Equal("P021009920915", scanned.Value!.Barcode);
    }

    [Fact]
    public async Task A_pallet_reopened_and_closed_again_keeps_the_code_on_its_label()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCO3");
        var (pallet, bags) = await PartPalletAsync(db, ids, "PCO3", 3, 2);
        var clock = new TestClock(new DateTimeOffset(2092, 7, 8, 9, 0, 0, TimeSpan.Zero));
        var service = ServiceAt(db, clock);

        var closed = await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(180), ids.UserId);
        await service.ReopenPalletAsync(pallet.Id);
        await service.ScanBagAsync(pallet.Id, new ScanBagRequest(bags[2].Barcode, null, 180), ids.UserId);
        clock.Advance(TimeSpan.FromHours(2));
        var again = await service.ClosePalletAsync(pallet.Id, new ClosePalletRequest(180), ids.UserId);

        Assert.Equal(closed.Value!.Barcode, again.Value!.Barcode);
        Assert.Single(await db.Barcodes.Where(
            b => b.ObjectType == BarcodeObjectType.Pallet && b.ObjectId == pallet.Id).ToListAsync());
    }

    [Fact]
    public async Task The_pallet_label_carries_P_in_front_of_the_bags_code()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PCO4");
        var (pallet, bags) = await PartPalletAsync(db, ids, "PCO4", 1, 1);
        var closed = (await NewService(db).ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId)).Value!;
        var stock = new ProducedStockService(db, FactoryData.Clock);

        var bagLabel = (await stock.GetLabelAsync(bags[0].Barcode)).Value!;
        var palletLabel = (await stock.GetLabelAsync(closed.Barcode)).Value!;

        Assert.Equal($"P{bagLabel.ProductCode}", palletLabel.ProductCode);
        Assert.Equal(palletLabel.ProductCode, palletLabel.HeadlineCode);
        Assert.Equal(closed.Barcode, palletLabel.Barcode);
    }

    [Fact]
    public async Task A_bags_label_carries_its_products_name_in_Arabic()
    {
        // The floor reads Arabic, so the bag's label prints the name in both (section 19.33).
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PAR1");
        var normal = await db.Products.FirstAsync(p => p.Id == ids.NormalProductId);
        var absorbent = await db.Products.FirstAsync(p => p.Id == ids.AbsorbentProductId);
        normal.ArabicName = "طبق كبير عادي";
        absorbent.ArabicName = "طبق امتصاص كبير";
        await db.SaveChangesAsync();

        var (_, bags) = await PartPalletAsync(db, ids, "PAR1", 1, 1);
        var label = (await new ProducedStockService(db, FactoryData.Clock).GetLabelAsync(bags[0].Barcode)).Value!;

        var made = label.ProductName == normal.Name ? normal : absorbent;
        Assert.Equal(made.ArabicName, label.ProductArabicName);
    }

    // ------------------------------------------------- lists a page at a time (19.41)

    [Fact]
    public async Task The_pallet_list_pages_without_repeating_a_pallet_and_counts_them_all()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PALPG");
        var made = new List<PalletDto>();
        for (var i = 0; i < 3; i++)
        {
            made.Add(await PalletAsync(db, ids));
        }

        var service = NewService(db);
        var onThisLine = new PalletListFilter(ShiftLineId: ids.ThermoShiftLineId);

        var first = await service.GetPalletsAsync(onThisLine, new PageRequest(null, 2));
        Assert.Equal(3, first.Total);
        Assert.Equal(2, first.Items.Count);
        Assert.NotNull(first.Next);

        var second = await service.GetPalletsAsync(onThisLine, new PageRequest(first.Next, 2));
        Assert.Single(second.Items);
        Assert.Null(second.Next);

        // Newest first, each pallet once.
        var listed = first.Items.Concat(second.Items).Select(p => p.PalletNumber).ToList();
        Assert.Equal(made.Select(p => p.PalletNumber).OrderDescending(), listed);
    }

    [Fact]
    public async Task The_pallet_list_is_searched_and_filtered_on_the_server()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PALSR");
        var bags = await BagsAsync(db, ids, "PALSR", 1);
        var filled = await PalletAsync(db, ids);
        var empty = await PalletAsync(db, ids);
        var service = NewService(db);
        await service.ScanBagAsync(filled.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);

        // The status as the badge reads it: one has a bag on it, the other none.
        var building = await service.GetPalletsAsync(
            new PalletListFilter(ShiftLineId: ids.ThermoShiftLineId, Status: PalletStatus.Opened));
        Assert.Equal(filled.Id, Assert.Single(building.Items).Id);

        var stillEmpty = await service.GetPalletsAsync(
            new PalletListFilter(ShiftLineId: ids.ThermoShiftLineId, Status: PalletStatus.Empty));
        Assert.Equal(empty.Id, Assert.Single(stillEmpty.Items).Id);

        // The product the first bag gave it, and a search on its colour.
        var product = await service.GetPalletsAsync(new PalletListFilter(
            ShiftLineId: ids.ThermoShiftLineId, ProductId: ids.NormalProductId));
        Assert.Equal(filled.Id, Assert.Single(product.Items).Id);

        var byColour = await service.GetPalletsAsync(new PalletListFilter(
            ShiftLineId: ids.ThermoShiftLineId, Search: bags[0].ColorName.ToUpperInvariant()));
        Assert.Equal(filled.Id, Assert.Single(byColour.Items).Id);
    }

    [Fact]
    public async Task Produced_stock_pages_through_three_kinds_without_repeating_a_row()
    {
        // A roll and the five bags it made, found by the roll's code. The bags are made in
        // one moment, so only the id keeps them apart across a page boundary.
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PRDPG");
        var bags = await BagsAsync(db, ids, "PRDPG", 5);
        var bagId = bags[0].Id;
        var rollCode = await db.ProducedBags
            .Where(b => b.Id == bagId)
            .Select(b => b.ThermoProduction.Roll.RollCode)
            .FirstAsync();

        var stock = new ProducedStockService(db, FactoryData.Clock);
        var seen = new List<ProducedStockItemDto>();
        string? after = null;
        var total = -1;
        do
        {
            var page = await stock.GetAsync(new ProducedStockFilter(Search: rollCode), new PageRequest(after, 2));
            Assert.True(page.Items.Count <= 2);
            total = page.Total;
            seen.AddRange(page.Items);
            after = page.Next;
        }
        while (after is not null);

        Assert.Equal(6, total);
        Assert.Equal(6, seen.Count);
        Assert.Equal(6, seen.Select(i => (i.Kind, i.Id)).Distinct().Count());
        Assert.Single(seen, i => i.Kind == "Roll");
        Assert.Equal(seen.OrderByDescending(i => i.CreatedAt).Select(i => i.CreatedAt), seen.Select(i => i.CreatedAt));
    }

    [Fact]
    public async Task Produced_stock_shows_a_pallets_general_code_never_its_number()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PRDGC");
        var bags = await BagsAsync(db, ids, "PRDGC", 1);
        var filled = await PalletAsync(db, ids);
        var empty = await PalletAsync(db, ids);
        await NewService(db).ScanBagAsync(filled.Id, new ScanBagRequest(bags[0].Barcode, null), ids.UserId);
        var stock = new ProducedStockService(db, FactoryData.Clock);

        var bagCode = Assert.Single((await stock.GetAsync(new ProducedStockFilter("Bag", Search: bags[0].Barcode))).Items).Code;
        var filledRow = Assert.Single((await stock.GetAsync(new ProducedStockFilter("Pallet", Search: filled.Barcode))).Items);
        var emptyRow = Assert.Single((await stock.GetAsync(new ProducedStockFilter("Pallet", Search: empty.Barcode))).Items);

        // P and the code of the bags on it (sections 19.26 and 19.42); nothing yet, "Empty".
        Assert.Equal($"P{bagCode}", filledRow.Code);
        Assert.Equal("Empty", emptyRow.Code);
        Assert.Equal(filled.Barcode, filledRow.Barcode);
    }

    // ------------------------------------------------- partial dispatch (19.47)

    /// <summary>A closed pallet holding three bags, ready to be sent out.</summary>
    private static async Task<PalletDto> ClosedPalletOfThreeAsync(ColorsDbContext db, FactoryData.Ids ids, string suffix)
    {
        var (pallet, _) = await PartPalletAsync(db, ids, suffix, 3, 3);
        var closed = await NewService(db).ClosePalletAsync(pallet.Id, new ClosePalletRequest(), ids.UserId);
        Assert.True(closed.IsSuccess, closed.Message);
        return closed.Value!;
    }

    [Fact]
    public async Task Some_bags_go_and_the_pallet_stays_partly_dispatched_with_the_rest()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PDS1");
        var pallet = await CompletedPalletAsync(db, ids, "PDS1");
        var service = NewService(db);
        var going = pallet.Bags.Take(4).Select(b => b.ProducedBagId).ToList();

        var sent = await service.DispatchBagsAsync(pallet.Id, new DispatchBagsRequest(going), ids.UserId);

        Assert.True(sent.IsSuccess, sent.Message);
        Assert.Equal(PalletStatus.PartlyDispatched.ToString(), sent.Value!.Status);
        Assert.Equal(11, sent.Value.BagCount);
        Assert.Null(sent.Value.ShippedAt);
        Assert.Equal(4, sent.Value.Bags.Count(b => b.DispatchedAt is not null));
        Assert.All(
            await db.ProducedBags.Where(b => going.Contains(b.Id)).ToListAsync(),
            b => Assert.Equal(ProducedBagStatus.Dispatched, b.Status));

        // Still stock that can leave, and it can still go whole.
        Assert.Contains(await service.GetPalletsInStockAsync(), p => p.Id == pallet.Id);
        var whole = await service.ShipPalletAsync(new ShipPalletRequest(null, pallet.Id), ids.UserId);
        Assert.Equal(PalletStatus.Shipped.ToString(), whole.Value!.Status);
    }

    [Fact]
    public async Task The_last_bags_dispatched_ship_the_pallet_and_taking_that_back_returns_it()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PDS2");
        var pallet = await ClosedPalletOfThreeAsync(db, ids, "PDS2");
        var service = NewService(db);
        var bags = pallet.Bags.Select(b => b.ProducedBagId).ToList();

        await service.DispatchBagsAsync(pallet.Id, new DispatchBagsRequest([bags[0]]), ids.UserId);
        var last = await service.DispatchBagsAsync(pallet.Id, new DispatchBagsRequest(bags.Skip(1).ToList()), ids.UserId);

        Assert.True(last.IsSuccess, last.Message);
        Assert.Equal(PalletStatus.Shipped.ToString(), last.Value!.Status);
        // Gone, it counts every bag that left with it — not the none still standing on it.
        Assert.Equal(3, last.Value.BagCount);

        // The pallet went bag by bag: its own "did not go" points to the last dispatch.
        var whole = await service.ReverseShipmentAsync(pallet.Id, new ReverseShipmentRequest("Wrong lorry"), ids.UserId);
        Assert.Equal("pallet.shippedByPartialDispatch", whole.MessageCode);

        var dispatches = (await service.GetPartialDispatchesAsync(100)).Where(d => d.PalletId == pallet.Id).ToList();
        Assert.Equal(2, dispatches.Count);
        var lastDispatch = dispatches.Single(d => d.EmptiedPallet);
        Assert.Equal(2, lastDispatch.BagCount);

        var back = await service.ReversePartialDispatchAsync(
            lastDispatch.Id, new ReversePalletDispatchRequest("Customer refused them"), ids.UserId);
        Assert.True(back.IsSuccess, back.Message);
        Assert.Equal(PalletStatus.PartlyDispatched.ToString(), back.Value!.Status);
        Assert.Equal(2, back.Value.BagCount);
        Assert.Null(back.Value.ShippedAt);

        var again = await service.ReversePartialDispatchAsync(
            lastDispatch.Id, new ReversePalletDispatchRequest("Twice"), ids.UserId);
        Assert.Equal("pallet.dispatchAlreadyReversed", again.MessageCode);
    }

    [Fact]
    public async Task Only_bags_standing_on_a_finished_pallet_can_be_dispatched()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PDS3");
        var service = NewService(db);

        // Still being built: nothing leaves.
        var (building, buildingBags) = await PartPalletAsync(db, ids, "PDS3", 2, 2);
        var early = await service.DispatchBagsAsync(
            building.Id, new DispatchBagsRequest([buildingBags[0].Id]), ids.UserId);
        Assert.Equal("pallet.notFinished", early.MessageCode);

        var pallet = await ClosedPalletOfThreeAsync(db, ids, "PDS3b");

        // A bag from another pallet is refused, and so is choosing nothing.
        var stranger = await service.DispatchBagsAsync(
            pallet.Id, new DispatchBagsRequest([buildingBags[0].Id]), ids.UserId);
        Assert.Equal("pallet.bagNotOnPallet", stranger.MessageCode);
        Assert.Equal("pallet.chooseBagsToDispatch",
            (await service.DispatchBagsAsync(pallet.Id, new DispatchBagsRequest([]), ids.UserId)).MessageCode);

        // A dispatched bag is not taken off as a scanning mistake.
        var sent = await service.DispatchBagsAsync(
            pallet.Id, new DispatchBagsRequest([pallet.Bags[0].ProducedBagId]), ids.UserId);
        var offAgain = await service.ReverseAssignmentAsync(
            sent.Value!.Bags.Single(b => b.DispatchedAt is not null).AssignmentId,
            new ReverseAssignmentRequest("Wrong scan"),
            ids.UserId);
        Assert.Equal("pallet.bagDispatched", offAgain.MessageCode);

        // Nor dispatched twice.
        var twice = await service.DispatchBagsAsync(
            pallet.Id, new DispatchBagsRequest([pallet.Bags[0].ProducedBagId]), ids.UserId);
        Assert.Equal("pallet.bagNotOnPallet", twice.MessageCode);
    }

    [Fact]
    public async Task The_status_filter_knows_a_partly_dispatched_pallet()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "PDS4");
        var pallet = await ClosedPalletOfThreeAsync(db, ids, "PDS4");
        var service = NewService(db);
        await service.DispatchBagsAsync(pallet.Id, new DispatchBagsRequest([pallet.Bags[0].ProducedBagId]), ids.UserId);

        var partly = await service.GetPalletsAsync(
            new PalletListFilter(ShiftLineId: ids.ThermoShiftLineId, Status: PalletStatus.PartlyDispatched));
        Assert.Equal(pallet.Id, Assert.Single(partly.Items).Id);

        var closed = await service.GetPalletsAsync(
            new PalletListFilter(ShiftLineId: ids.ThermoShiftLineId, Status: PalletStatus.ClosedNotFull));
        Assert.Empty(closed.Items);
    }
}
