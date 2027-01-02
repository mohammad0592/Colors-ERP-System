using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Colors.Application.Features.Reports;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Reports;
using Colors.Infrastructure.Services.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Colors.UnitTests.Reports;

/// <summary>The stocktake report (specification section 19.84), without a database.</summary>
public partial class StocktakeReportTests
{
    private static readonly DateTimeOffset Applied = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A question that cannot become SQL compiles, and fails the first time somebody opens the
    /// report. All of them are asked here, of a database that has one stocktake and no rolls.
    /// </summary>
    [Fact]
    public async Task Every_question_the_report_asks_becomes_sql()
    {
        var asked = new Asked();
        await using var db = asked.Context();

        foreach (var filter in new[]
                 {
                     new StocktakeReportFilter(),
                     new StocktakeReportFilter(StocktakeReportPart.TakenOut, ColorId: 1, TypeId: 2),
                 })
        {
            var report = await new StocktakeReportService(db).GetAsync(7, filter);
            Assert.True(report.IsSuccess, report.Message);
            Assert.Equal(3, report.Value!.Number);
            Assert.Equal(0, report.Value.Stayed.Rolls);
        }

        Assert.Contains(asked.Commands, sql => sql.Contains("\"ThermoProductions\"", StringComparison.Ordinal));
        Assert.Contains(asked.Commands, sql => sql.Contains("\"RollTestReports\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_list_of_stocktakes_becomes_sql()
    {
        var asked = new Asked { HasStocktake = false };
        await using var db = asked.Context();
        var service = new DeportedReportService(db, TimeProvider.System);

        Assert.Empty(await service.GetStocktakesAsync());
        Assert.Equal("reports.noStocktake", (await service.SetStocktakeAsync(7, true, 1)).MessageCode);
        Assert.Equal(
            "reports.noStocktake",
            (await new StocktakeReportService(db).GetAsync(7, new StocktakeReportFilter())).MessageCode);
    }

    [Fact]
    public void The_excel_file_has_the_screens_rolls_and_totals()
    {
        static StocktakeReportRollDto Roll(string code, decimal? weight, string result, string was = "InStock") => new(
            code, "RN-W", 1, "Normal", "White", new DateOnly(2026, 12, 20), "A", weight, 1200m, 4m, 2.9m, null,
            result, was, "Counter", Applied, "Available", null);

        var taken = new StocktakeReportAmountDto(1, 90.5m, 1200m, 0);
        var stayed = new StocktakeReportAmountDto(2, 95m, 2400m, 1);
        var none = new StocktakeReportAmountDto(0, 0m, 0m, 0);
        var file = new StocktakeReportExcel().Build(
            new StocktakeReportDto(
                7, 3, "Opener", Applied.AddHours(-2), "Applier", Applied,
                new StocktakeReportFilter(ColorId: 1),
                new StocktakeReportAmountDto(3, 185.5m, 3600m, 1), taken, none, stayed, 0,
                [
                    new(StocktakeReportPart.TakenOut, [Roll("05N-White", 90.5m, "TakenOut")], taken),
                    new(StocktakeReportPart.Stayed,
                        [Roll("06N-White", 95m, "Counted", "PartUsed"), Roll("07N-White", null, "PutBack", "WrittenOff")], stayed),
                ],
                [new("RN-W", "Normal", "White", new(3, 185.5m, 3600m, 1), taken, none, stayed)],
                [new MonthlyReportOptionDto(1, "White")],
                []),
            TimeSpan.FromHours(2));

        using var workbook = new XLWorkbook(new MemoryStream(file));
        var sheet = workbook.Worksheets.First();
        var text = sheet.CellsUsed().Select(c => c.GetFormattedString()).ToList();

        Assert.Contains("29/12/2026 12:00 — Applier", text);
        // A file of one colour says so.
        Assert.Contains("White", sheet.Cell(8, 3).GetString(), StringComparison.Ordinal);
        foreach (var code in new[] { "05N-White", "06N-White", "07N-White" })
        {
            Assert.Contains(code, text);
        }

        Assert.Contains(text, t => t.EndsWith("was Written off", StringComparison.Ordinal));
        Assert.Contains(text, t => t.EndsWith("part used", StringComparison.Ordinal));
        // The rolls with no weight are left blank, not written as nothing at all weighed.
        var unweighed = sheet.CellsUsed().Single(c => c.GetFormattedString() == "07N-White").Address.RowNumber;
        Assert.True(sheet.Cell(unweighed, 8).IsEmpty());
        // The total under those that stayed is a sum of what is above it.
        Assert.Equal(95d, sheet.Cell(unweighed + 1, 8).GetDouble());
    }

    private sealed partial class Asked : DbCommandInterceptor
    {
        private static readonly Dictionary<string, object> Stocktake = new()
        {
            ["Id"] = 7,
            ["Number"] = 3,
            ["Status"] = "Applied",
            ["CountsRolls"] = true,
            ["CountsBagsAndPallets"] = true,
            ["CountsRecycle"] = true,
            ["OpenedByUserId"] = 1,
            ["OpenedAt"] = Applied.AddHours(-2),
            ["AppliedByUserId"] = 1,
            ["AppliedAt"] = Applied,
        };

        public bool HasStocktake { get; init; } = true;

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

            var table = new DataTable();
            if (HasStocktake && command.CommandText.Contains("FROM \"Stocktakes\" AS", StringComparison.Ordinal))
            {
                var columns = Column().Matches(command.CommandText.Split("FROM")[0])
                    .Select(m => m.Groups[1].Value)
                    .ToList();
                foreach (var column in columns)
                {
                    table.Columns.Add(column, Stocktake.GetValueOrDefault(column)?.GetType() ?? typeof(object));
                }

                table.Rows.Add(columns.Select(c => Stocktake.GetValueOrDefault(c, DBNull.Value)).ToArray());
            }
            else
            {
                for (var i = 0; i < 100; i++)
                {
                    table.Columns.Add($"c{i}", typeof(object));
                }
            }

            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
        }

        [GeneratedRegex("\\w+\\.\"(\\w+)\"")]
        private static partial Regex Column();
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
