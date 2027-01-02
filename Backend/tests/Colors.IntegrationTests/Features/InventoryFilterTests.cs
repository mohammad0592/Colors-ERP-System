using Colors.Application.Features.Inventory;
using Colors.Application.Features.Production;
using Colors.Domain.Constants;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.Production;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// The Inventory by month, by type and by age (specification section 19.78).
///
/// What must hold: a period begins with what the one before it ended with, the totals count
/// exactly the rows the list shows, and nothing is lost or counted twice at midnight on the
/// last day of a month. A database of its own, since it counts everything in it.
/// </summary>
public class InventoryFilterTests : IAsyncLifetime
{
    private readonly DatabaseFixture _fixture = new();

    public Task InitializeAsync() => _fixture.InitializeAsync();

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private static InventoryService Store(ColorsDbContext db) =>
        new(db, new StockLedger(db, TimeProvider.System), FactoryData.Clock, NullLogger<InventoryService>.Instance);

    private static async Task MoveAsync(
        ColorsDbContext db, FactoryData.Ids ids, string type, decimal quantity, DateTimeOffset at)
    {
        var moved = await new StockLedger(db, new TestClock(at)).PostAsync(ids.GppsId, type, quantity, ids.UserId, "Test");
        Assert.True(moved.IsSuccess, moved.Message);
    }

    /// <summary>October: 100 in. November: 40 out, 10 of it at its very last second. December: 500 in, 60 out.</summary>
    private static async Task<FactoryData.Ids> ThreeMonthsAsync(ColorsDbContext db)
    {
        var ids = await FactoryData.CreateAsync(db, "IFP");
        await MoveAsync(db, ids, MovementTypeNames.Receive, 100, new(2026, 10, 5, 9, 0, 0, TimeSpan.Zero));
        await MoveAsync(db, ids, MovementTypeNames.Issue, 30, new(2026, 11, 10, 9, 0, 0, TimeSpan.Zero));
        await MoveAsync(db, ids, MovementTypeNames.Issue, 10, new(2026, 11, 30, 23, 59, 59, TimeSpan.Zero));
        await MoveAsync(db, ids, MovementTypeNames.Receive, 500, new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        await MoveAsync(db, ids, MovementTypeNames.Issue, 60, new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
        return ids;
    }

    [Fact]
    public async Task A_period_begins_where_the_one_before_it_ended()
    {
        await using var db = _fixture.CreateContext();
        var ids = await ThreeMonthsAsync(db);
        var store = Store(db);

        async Task<StockBalanceDto> OverAsync(DateOnly? from, DateOnly? to) =>
            (await store.GetPeriodAsync(from, to)).Single(m => m.MaterialId == ids.GppsId).Balance;

        Assert.Equal(new StockBalanceDto(0, 100, 0, 100, 1), await OverAsync(new(2026, 10, 1), new(2026, 10, 31)));
        Assert.Equal(new StockBalanceDto(100, 0, 40, 60, 2), await OverAsync(new(2026, 11, 1), new(2026, 11, 30)));
        Assert.Equal(new StockBalanceDto(60, 500, 60, 500, 2), await OverAsync(new(2026, 12, 1), new(2026, 12, 31)));
        Assert.Equal(new StockBalanceDto(0, 600, 100, 500, 5), await OverAsync(new(2026, 1, 1), new(2026, 12, 31)));
        Assert.Equal(new StockBalanceDto(0, 600, 100, 500, 5), await OverAsync(null, null));

        // Nothing moved: what there was is what there is.
        Assert.Equal(new StockBalanceDto(560, 0, 0, 560, 0), await OverAsync(new(2026, 12, 5), new(2026, 12, 6)));
    }

    [Fact]
    public async Task One_materials_history_goes_month_by_month_and_year_by_year()
    {
        await using var db = _fixture.CreateContext();
        var ids = await ThreeMonthsAsync(db);
        var store = Store(db);

        var months = (await store.GetHistoryAsync(ids.GppsId)).Value!;
        Assert.Equal(["2026-12", "2026-11", "2026-10"], months.Select(m => m.Period));
        Assert.Equal([500m, 60m, 100m], months.Select(m => m.Balance.Closing));
        Assert.Equal([60m, 100m, 0m], months.Select(m => m.Balance.Opening));

        // Cut off before today, it still ends with what there was on that day.
        var toNovember = (await store.GetHistoryAsync(ids.GppsId, from: new(2026, 11, 1), to: new(2026, 11, 30))).Value!;
        Assert.Equal(new StockBalanceDto(100, 0, 40, 60, 2), Assert.Single(toNovember).Balance);

        Assert.Equal(
            new StockBalanceDto(0, 600, 100, 500, 5),
            Assert.Single((await store.GetHistoryAsync(ids.GppsId, byYear: true)).Value!).Balance);

        // The packing storekeeper is not told about the raw material (section 19.37).
        Assert.False((await store.GetHistoryAsync(ids.GppsId, scope: MaterialScope.PackingOnly)).IsSuccess);
    }

    [Fact]
    public async Task The_movements_are_filtered_by_day_type_person_and_material()
    {
        await using var db = _fixture.CreateContext();
        var ids = await ThreeMonthsAsync(db);
        var store = Store(db);
        var choices = await store.GetMovementChoicesAsync(MaterialScope.RawOnly);
        var issue = choices.Types.Single(t => t.Name == MovementTypeNames.Issue).Id;
        var category = await db.Materials.Where(m => m.Id == ids.GppsId).Select(m => m.CategoryId).SingleAsync();

        async Task<int> CountAsync(MovementFilter filter) => (await store.GetMovementsAsync(filter)).Total;
        var november = new MovementFilter(ids.GppsId, From: new(2026, 11, 1), To: new(2026, 11, 30));

        Assert.Equal(2, await CountAsync(november));
        Assert.Equal(2, await CountAsync(november with { MovementTypeId = issue, UserId = ids.UserId, CategoryId = category }));
        Assert.Equal(0, await CountAsync(november with { UserId = ids.UserId + 1000 }));
        Assert.Equal(3, await CountAsync(new MovementFilter(ids.GppsId, MovementTypeId: issue)));
        Assert.Equal(5, await CountAsync(new MovementFilter(Search: "gpps ifp")));
        Assert.Contains(choices.Users, u => u.Id == ids.UserId);
        Assert.Equal(2026, choices.FirstYear);
        // The wooden pallets every test factory starts with are not raw material.
        Assert.DoesNotContain(
            await store.GetPeriodAsync(null, null, MaterialScope.PackingOnly), m => m.MaterialId == ids.GppsId);
    }

    /// <summary>
    /// Five rolls: two white this month and one last month, one black 100 days old, and one
    /// black that is scrapped. The first is not weighed.
    /// </summary>
    private static async Task<(int Family, int White, int Black)> RollsAsync(ColorsDbContext db, DateOnly today)
    {
        var ids = await FactoryData.CreateAsync(db, "IFR");
        var family = new RecipeFamily
        {
            Name = "Family IFR",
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
        var white = new Color { Name = "White", Code = "W" };
        var black = new Color { Name = "Black", Code = "B" };
        db.AddRange(family, white, black);
        await db.SaveChangesAsync();

        var production = new ProductionService(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        (Color Colour, DateOnly Day, RollStatus Status, decimal? Weight)[] wanted =
        [
            (white, today, RollStatus.NeedsTest, null),
            (white, today, RollStatus.Available, 100m),
            (white, monthStart.AddDays(-1), RollStatus.Processed, 90m),
            (black, today.AddDays(-100), RollStatus.Available, 80m),
            (black, today, RollStatus.Scrapped, 70m),
        ];
        foreach (var (colour, day, status, weight) in wanted)
        {
            var made = await production.LogRollAsync(
                db, new CreateRollRequest(ids.ShiftLineId, family.Versions[0].Id, colour.Id, null, null, null), ids.UserId);
            Assert.True(made.IsSuccess, made.Message);
            var roll = await db.Rolls.SingleAsync(r => r.Id == made.Value!.Id);
            roll.ProductionDate = day;
            roll.ProducedAt = new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero).AddSeconds(roll.Id);
            roll.Status = status;
            roll.Weight = weight;
            roll.Length = weight is null ? null : 1000m;
            await db.SaveChangesAsync();
        }

        return (family.Id, white.Id, black.Id);
    }

    [Fact]
    public async Task The_totals_count_what_the_list_shows()
    {
        await using var db = _fixture.CreateContext();
        var today = FactoryData.Clock.Today;
        var (family, white, black) = await RollsAsync(db, today);
        var stock = new ProducedStockService(db, FactoryData.Clock);
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        var every = new ProducedStockFilter("Roll");
        ProducedStockFilter[] filters =
        [
            every,
            every with { TypeId = family },
            every with { ColorId = white },
            every with { From = monthStart, To = today },
            every with { InStoreOnly = true },
            every with { InStoreOnly = true, Age = "91-180" },
            every with { Status = "Needs test" },
            every with { Search = "black" },
        ];
        int[] expected = [5, 5, 3, 3, 3, 1, 1, 2];
        for (var i = 0; i < filters.Length; i++)
        {
            Assert.Equal(expected[i], (await stock.GetAsync(filters[i])).Total);
            foreach (var groupBy in Enum.GetValues<ProducedGrouping>())
            {
                var summary = await stock.GetSummaryAsync(filters[i], groupBy);
                Assert.Equal(expected[i], summary.Totals.Count);
                Assert.Equal(expected[i], summary.Groups.Sum(g => g.Totals.Count));
            }
        }

        // The roll not weighed yet is said, not taken for a roll of no weight.
        var byColour = await stock.GetSummaryAsync(every, ProducedGrouping.Colour);
        Assert.Equal(new ProducedTotalsDto(5, 340m, 4000m, 0, 0, 1), byColour.Totals);
        Assert.Equal([$"{white}", $"{black}"], byColour.Groups.Select(g => g.Key));

        var byMonth = await stock.GetSummaryAsync(every with { ColorId = white }, ProducedGrouping.Month);
        Assert.Equal($"{today:yyyy-MM}", byMonth.Groups[0].Key);
        Assert.Equal(2, byMonth.Groups[0].Totals.Count);

        // Each group opens a list of what it counted.
        foreach (var age in (await stock.GetSummaryAsync(every, ProducedGrouping.Age)).Groups)
        {
            Assert.Equal(age.Totals.Count, (await stock.GetAsync(every with { Age = age.Key })).Total);
        }

        var choices = await stock.GetChoicesAsync("Roll");
        Assert.Equal(["Black", "White"], choices.Colours.Select(c => c.Name));
        Assert.Equal(family, Assert.Single(choices.Types).Id);
    }

    [Fact]
    public async Task Oldest_first_pages_through_every_roll_once()
    {
        await using var db = _fixture.CreateContext();
        await RollsAsync(db, FactoryData.Clock.Today);
        var stock = new ProducedStockService(db, FactoryData.Clock);

        var oldest = await Pages.AllAsync(page => stock.GetAsync(new ProducedStockFilter(OldestFirst: true), page));
        var newest = await Pages.AllAsync(page => stock.GetAsync(new ProducedStockFilter(), page));

        Assert.Equal(5, oldest.Count);
        Assert.Equal(newest.Select(r => r.Id).Reverse(), oldest.Select(r => r.Id));
    }

    [Fact]
    public async Task Pallets_and_bags_are_totalled_too()
    {
        // Nothing made: every question is still one the database can answer.
        await using var db = _fixture.CreateContext();
        var stock = new ProducedStockService(db, FactoryData.Clock);
        foreach (var kind in new[] { "Bag", "Pallet" })
        {
            var filter = new ProducedStockFilter(
                kind, Search: "x", InStoreOnly: true, From: new(2026, 1, 1), To: new(2026, 12, 31), Age: "0-30");
            foreach (var groupBy in Enum.GetValues<ProducedGrouping>())
            {
                Assert.Equal(0, (await stock.GetSummaryAsync(filter, groupBy)).Totals.Count);
            }

            Assert.Empty((await stock.GetAsync(filter with { OldestFirst = true })).Items);
            Assert.Null((await stock.GetChoicesAsync(kind)).FirstYear);
        }
    }
}
