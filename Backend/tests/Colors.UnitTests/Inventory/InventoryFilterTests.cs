using System.Data;
using System.Data.Common;
using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Application.Features.Recycler;
using Colors.Domain.Entities.Production;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.Recycler;
using Colors.Infrastructure.Services.ShiftSchedule;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colors.UnitTests.Inventory;

/// <summary>
/// The Inventory filters (specification section 19.78), without a database.
///
/// Each filter is a question written in C# that has to become SQL, and one that cannot be
/// turned into SQL compiles perfectly well and fails the first time somebody picks it. There
/// are too many combinations to click through, so all of them are asked here of a connection
/// that answers with nothing. What the answers should be is the integration tests' business.
/// </summary>
public class InventoryFilterTests
{
    private static readonly DateOnly First = new(2026, 12, 1);
    private static readonly DateOnly Last = new(2026, 12, 31);

    [Theory]
    [InlineData(null)]
    [InlineData("Roll")]
    [InlineData("Bag")]
    [InlineData("Pallet")]
    public async Task Every_filter_on_produced_stock_becomes_sql(string? kind)
    {
        var asked = new Asked();
        await using var db = asked.Context();
        var service = new ProducedStockService(db, Clock());
        var after = Cursor.Encode(Cursor.Of(DateTimeOffset.UtcNow), 1, 7);

        foreach (var status in service.GetStatuses(kind))
        {
            await service.GetAsync(new ProducedStockFilter(kind, status));
        }

        foreach (var oldestFirst in new[] { true, false })
        {
            await service.GetAsync(
                new ProducedStockFilter(
                    kind, null, "31", AvailableOnly: true, InStoreOnly: true, TypeId: 2, ColorId: 3, ShiftId: 1,
                    From: First, To: Last, Age: "31-60", OldestFirst: oldestFirst),
                new PageRequest(after));
        }

        Assert.NotEmpty(asked.Commands);
    }

    [Theory]
    [InlineData("Roll")]
    [InlineData("Bag")]
    [InlineData("Pallet")]
    public async Task Every_total_of_produced_stock_becomes_sql(string kind)
    {
        var asked = new Asked();
        await using var db = asked.Context();
        var service = new ProducedStockService(db, Clock());
        var filter = new ProducedStockFilter(kind, null, "31", InStoreOnly: true, TypeId: 2, From: First, To: Last);

        foreach (var groupBy in Enum.GetValues<ProducedGrouping>())
        {
            var summary = await service.GetSummaryAsync(filter, groupBy);
            Assert.Empty(summary.Groups);
        }

        await service.GetChoicesAsync(kind);
        // Added up by the database: a screen's filter must never read every bag ever made.
        Assert.Contains(asked.Commands, sql => sql.Contains("GROUP BY", StringComparison.Ordinal));
        // Becomes SQL without complaint, and is then refused: it has no type to add up in.
        Assert.DoesNotContain(asked.Commands, sql => sql.Contains("sum(NULL", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Every_filter_on_the_movements_becomes_sql()
    {
        var asked = new Asked();
        await using var db = asked.Context();
        var service = new InventoryService(
            db, new StockLedger(db, TimeProvider.System), Clock(), NullLogger<InventoryService>.Instance);

        foreach (var scope in Enum.GetValues<MaterialScope>())
        {
            await service.GetMovementsAsync(
                new MovementFilter(1, scope, 2, "pp", 3, 4, First, Last),
                new PageRequest(Cursor.Encode(Cursor.Of(DateTimeOffset.UtcNow), 7)));
            await service.GetMovementChoicesAsync(scope);
            await service.GetPeriodAsync(First, Last, scope);
            await service.GetPeriodAsync(null, null, scope);
        }

        await service.GetHistoryAsync(1, byYear: false, First, Last);
        Assert.Contains(asked.Commands, sql => sql.Contains("GROUP BY", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_recycled_containers_are_filtered_by_day_in_sql()
    {
        var asked = new Asked();
        await using var db = asked.Context();
        var service = new RecyclerService(
            db, new StockLedger(db, TimeProvider.System), TimeProvider.System, Clock());

        await service.GetContainersAsync(new RecycledContainerFilter(true, 3, "C01", First, Last));

        Assert.Contains(asked.Commands, sql => sql.Contains("ProductionDate", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Where_a_container_has_been_is_asked_in_sql()
    {
        var asked = new Asked();
        await using var db = asked.Context();

        Assert.Empty(await ContainerTrail.ReadAsync(db, [1, 2], default));
        var still = await ContainerTrail.StillInAsync(
            db, [new RecycledContainer { Id = 1, RemainingWeight = 4m }], default);
        Assert.Equal(4m, still[1]);

        Assert.Contains(asked.Commands, sql => sql.Contains("LeftoverContainerId", StringComparison.Ordinal));
    }

    [Fact]
    public void A_factory_day_starts_at_the_factorys_midnight()
    {
        var clock = new FactoryClock(
            TimeProvider.System, TimeZoneInfo.CreateCustomTimeZone("Factory", TimeSpan.FromHours(2), "Factory", "Factory"));

        // In UTC the first of December starts at ten in the evening of the day before.
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 22, 0, 0, TimeSpan.Zero), clock.StartOf(First));
        Assert.Equal(TimeSpan.Zero, clock.StartOf(First).Offset);
        Assert.Equal(First, clock.DayOf(clock.StartOf(First)));
        Assert.Equal(First.AddDays(-1), clock.DayOf(clock.StartOf(First).AddTicks(-1)));
    }

    [Fact]
    public void The_ages_follow_each_other_with_no_day_between_them()
    {
        Assert.Equal(0, StockAge.Steps[0].FromDays);
        Assert.Null(StockAge.Steps[^1].ToDays);
        for (var i = 1; i < StockAge.Steps.Count; i++)
        {
            Assert.Equal(StockAge.Steps[i - 1].ToDays + 1, StockAge.Steps[i].FromDays);
        }
    }

    private static FactoryClock Clock() => new(TimeProvider.System, TimeZoneInfo.Utc);

    /// <summary>A PostgreSQL that is never spoken to: it keeps each question and answers "nothing".</summary>
    private sealed class Asked : DbCommandInterceptor
    {
        private static readonly (string Start, Type Type, object Answer)[] Figures =
        [
            ("SELECT count(*)", typeof(int), 0),
            ("SELECT EXISTS", typeof(bool), true),
            ("SELECT min(", typeof(DateTime), DBNull.Value),
            ("SELECT COALESCE(sum(", typeof(decimal), 0m),
        ];

        public List<string> Commands { get; } = [];

        public ColorsDbContext Context() => new(
            new DbContextOptionsBuilder<ColorsDbContext>()
                .UseNpgsql("Host=nowhere.invalid")
                .AddInterceptors(this, new NoConnection())
                .Options);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);

            // A figure always has a row, even when it says none; a list has no rows, and as
            // many columns as the longest of them reads.
            var table = new DataTable();
            if (Figures.FirstOrDefault(f => command.CommandText.StartsWith(f.Start, StringComparison.Ordinal))
                is { Start: not null } figure)
            {
                table.Columns.Add("figure", figure.Type);
                table.Rows.Add(figure.Answer);
            }
            else
            {
                for (var i = 0; i < 300; i++)
                {
                    table.Columns.Add($"c{i}", typeof(object));
                }
            }

            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
        }
    }

    private sealed class NoConnection : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(InterceptionResult.Suppress());
    }
}
