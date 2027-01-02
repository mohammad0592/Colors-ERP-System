using Colors.Application.Common.Models;
using Colors.Application.Features.Reports;
using Colors.Domain.Entities.Stocktaking;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Reports;

/// <summary>
/// What one applied stocktake did to the rolls (specification section 19.84): which it took
/// out of the inventory, which stayed, and what they weigh.
///
/// Worked out from each roll's own history, as <see cref="RollsAtStocktake"/> explains.
/// Weights are the rolls' weights now: one corrected since is corrected here too.
/// </summary>
public class StocktakeReportService(ColorsDbContext db) : IStocktakeReportService
{
    private static readonly RollStatus[] InStockNow =
        [RollStatus.NeedsTest, RollStatus.Available, RollStatus.NotCompleted];

    private sealed record Found(StocktakeRollResult Result, RollWas Was);

    /// <summary>A roll in the report, and what it is added up by.</summary>
    private sealed record Row(StocktakeReportRollDto Roll, StocktakeRollResult Result);

    public async Task<Result<StocktakeReportDto>> GetAsync(
        int stocktakeId,
        StocktakeReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        var stocktake = await db.Stocktakes.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == stocktakeId, cancellationToken);
        if (stocktake is not { Status: StocktakeStatus.Applied, AppliedAt: { } appliedAt, CountsRolls: true })
        {
            return Result<StocktakeReportDto>.Failure(
                ErrorCode.NotFound,
                "There is no report of this stocktake: it was not applied, or did not count the rolls.",
                "reports.noStocktake");
        }

        var scans = (await db.StocktakeScans.AsNoTracking()
                .Where(s => s.StocktakeId == stocktakeId
                            && s.ObjectType == BarcodeObjectType.Roll
                            && s.ObjectId != null)
                .Select(s => new { RollId = s.ObjectId!.Value, s.ScannedByUserId, s.ScannedAt })
                .ToListAsync(cancellationToken))
            // An old roll has two labels, and both may have been scanned.
            .GroupBy(s => s.RollId)
            .ToDictionary(g => g.Key, g => g.MinBy(s => s.ScannedAt)!);

        var found = await WhereTheyWereAsync(stocktake, appliedAt, scans.Keys.ToHashSet(), cancellationToken);
        var types = await RollTypes.LoadAsync(db, cancellationToken);
        var recipes = types.Of(filter.TypeId);
        var ids = found.Keys.ToList();

        var rolls = await db.Rolls.AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .Where(r => filter.ColorId == null || r.ColorId == filter.ColorId)
            .Where(r => filter.TypeId == null || recipes.Contains(r.RecipeVersion.RecipeFamilyId))
            .Select(r => new
            {
                r.Id,
                r.RollNumber,
                r.RollCode,
                r.GeneralCode,
                r.RecipeVersion.RecipeNumber,
                r.RecipeVersion.RecipeFamilyId,
                Colour = r.Color.Name,
                r.ProductionDate,
                ShiftName = r.Batch.ShiftLine.ShiftReport.Shift.Name,
                r.ProducedAt,
                r.Weight,
                r.Length,
                r.Status,
                r.Notes,
                r.TestReport,
            })
            .ToListAsync(cancellationToken);

        var userIds = scans.Values.Select(s => s.ScannedByUserId)
            .Append(stocktake.OpenedByUserId)
            .Append(stocktake.AppliedByUserId ?? 0)
            .Distinct()
            .ToList();
        var names = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        // As the warehouse is walked: one type and colour together, and in those by number.
        var rows = rolls
            .OrderBy(r => types.NameOf(r.RecipeFamilyId), StringComparer.Ordinal)
            .ThenBy(r => r.Colour, StringComparer.Ordinal)
            .ThenBy(r => r.RollNumber)
            .ThenBy(r => r.ProducedAt)
            .Select(r =>
            {
                var (result, was) = found[r.Id];
                var scan = scans.GetValueOrDefault(r.Id);
                return new Row(
                    new StocktakeReportRollDto(
                        r.RollCode,
                        r.GeneralCode,
                        r.RecipeNumber,
                        types.NameOf(r.RecipeFamilyId),
                        r.Colour,
                        r.ProductionDate,
                        r.ShiftName,
                        r.Weight,
                        r.Length,
                        r.TestReport?.PlateWeight,
                        r.TestReport?.AverageThickness,
                        r.TestReport?.AbsorbencyPercentage,
                        result.ToString(),
                        was.ToString(),
                        scan is null ? null : names.GetValueOrDefault(scan.ScannedByUserId, "—"),
                        scan?.ScannedAt,
                        r.Status.ToString(),
                        r.Notes),
                    result);
            })
            .ToList();

        return Result<StocktakeReportDto>.Success(new StocktakeReportDto(
            stocktake.Id,
            stocktake.Number,
            names.GetValueOrDefault(stocktake.OpenedByUserId, "—"),
            stocktake.OpenedAt,
            names.GetValueOrDefault(stocktake.AppliedByUserId ?? 0, "—"),
            appliedAt,
            filter,
            Add(rows.Where(WasThere)),
            Add(rows.Where(IsTakenOut)),
            Add(rows.Where(IsPutBack)),
            Add(rows.Where(Stays)),
            rows.Count(r => r.Result == StocktakeRollResult.NotCounted),
            Enum.GetValues<StocktakeReportPart>()
                .Where(part => filter.Part is null || filter.Part == part)
                .Select(part => Section(part, rows))
                // Usually there are none, and an empty table would only raise a question.
                .Where(s => s.Part != StocktakeReportPart.NotInStock || s.Rolls.Count > 0 || filter.Part is not null)
                .ToList(),
            Kinds(rows),
            await db.Colors
                .Where(c => c.IsActive)
                .OrderBy(c => c.Name)
                .Select(c => new MonthlyReportOptionDto(c.Id, c.Name))
                .ToListAsync(cancellationToken),
            types.InUse));
    }

    /// <summary>What the stocktake said about each roll it had to do with.</summary>
    private async Task<Dictionary<int, Found>> WhereTheyWereAsync(
        Stocktake stocktake,
        DateTimeOffset appliedAt,
        HashSet<int> scanned,
        CancellationToken cancellationToken)
    {
        // What every stocktake changed, this one's with the others'. A roll written off at one
        // and found at the next was in stock, then not, then in stock again.
        var changes = (await db.StocktakeChanges.AsNoTracking()
                .Where(c => c.ObjectType == BarcodeObjectType.Roll && c.Stocktake.AppliedAt != null)
                .Select(c => new { c.ObjectId, c.StocktakeId, c.Kind, At = c.Stocktake.AppliedAt!.Value })
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.ObjectId);
        // Changed by this one or by a later one: of the others, one not in stock now was not
        // in stock then either, unless something below has happened to it since.
        var changed = changes.Where(c => c.Any(x => x.At >= appliedAt)).Select(c => c.Key).ToList();
        var scannedIds = scanned.ToList();

        var rolls = await db.Rolls.AsNoTracking()
            // Made by then. No shift is open while a stocktake counts, so a roll is from before
            // it exactly when its shift is — whatever out time was typed for it.
            .Where(r => r.Batch.ShiftLine.ShiftReport.OpenedAt <= appliedAt)
            .Where(r => InStockNow.Contains(r.Status)
                        || scannedIds.Contains(r.Id)
                        || changed.Contains(r.Id)
                        || r.RemovedAt > appliedAt
                        || db.ThermoProductions.Any(p => p.RollId == r.Id
                                                         && (p.StartedAt > appliedAt
                                                             || p.FinishedAt == null
                                                             || p.FinishedAt > appliedAt
                                                             || p.ShiftLine.ShiftReport.OpenedAt > appliedAt)))
            .Select(r => new { r.Id, r.Status, r.RemovedAt })
            .ToListAsync(cancellationToken);

        var ids = rolls.Select(r => r.Id).ToList();
        var runs = (await db.ThermoProductions.AsNoTracking()
                .Where(p => ids.Contains(p.RollId))
                .Select(p => new
                {
                    p.RollId,
                    p.StartedAt,
                    p.FinishedAt,
                    Unfinished = p.UnfinishedReason != null,
                    ShiftOpenedAt = p.ShiftLine.ShiftReport.OpenedAt,
                })
                .ToListAsync(cancellationToken))
            .ToLookup(p => p.RollId);

        var found = new Dictionary<int, Found>();
        foreach (var roll in rolls)
        {
            var events = new List<RollEvent>();
            foreach (var run in runs[roll.Id])
            {
                // The times are typed, and may be typed wrong; a run is never from before its shift.
                var started = Later(run.StartedAt, run.ShiftOpenedAt);
                events.Add(new RollEvent(started, RollWas.InThermo));
                if (run.FinishedAt is { } finished)
                {
                    events.Add(new RollEvent(
                        Later(finished, started), run.Unfinished ? RollWas.PartUsed : RollWas.Formed));
                }
            }

            events.AddRange(changes[roll.Id].Select(c => new RollEvent(
                c.At,
                c.Kind == StocktakeChangeKind.Missing ? RollWas.WrittenOff : RollWas.InStock,
                c.StocktakeId)));

            // A roll written off has its date here as well; the stocktake that did it is above.
            if (roll is { RemovedAt: { } removed, Status: RollStatus.Scrapped or RollStatus.Cancelled })
            {
                events.Add(new RollEvent(
                    removed, roll.Status == RollStatus.Scrapped ? RollWas.Scrapped : RollWas.Cancelled));
            }

            var (before, after) = RollsAtStocktake.At(events, stocktake.Id, appliedAt);
            if (RollsAtStocktake.Result(before, after, scanned.Contains(roll.Id)) is { } result)
            {
                found[roll.Id] = new Found(result, before);
            }
        }

        return found;
    }

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private static bool IsTakenOut(Row row) => row.Result == StocktakeRollResult.TakenOut;

    private static bool IsPutBack(Row row) => row.Result == StocktakeRollResult.PutBack;

    private static bool WasThere(Row row) =>
        row.Result is StocktakeRollResult.Counted or StocktakeRollResult.NotCounted or StocktakeRollResult.TakenOut;

    private static bool Stays(Row row) =>
        row.Result is StocktakeRollResult.Counted or StocktakeRollResult.NotCounted or StocktakeRollResult.PutBack;

    private static StocktakeReportAmountDto Add(IEnumerable<Row> rows)
    {
        var rolls = rows.Select(r => r.Roll).ToList();
        return new StocktakeReportAmountDto(
            rolls.Count,
            rolls.Sum(r => r.Weight ?? 0m),
            rolls.Sum(r => r.Length ?? 0m),
            rolls.Count(r => r.Weight is null));
    }

    private static StocktakeReportSectionDto Section(StocktakeReportPart part, List<Row> rows)
    {
        var those = rows
            .Where(part switch
            {
                StocktakeReportPart.TakenOut => IsTakenOut,
                StocktakeReportPart.Stayed => Stays,
                _ => r => r.Result == StocktakeRollResult.NotInStock,
            })
            .ToList();
        return new StocktakeReportSectionDto(part, those.Select(r => r.Roll).ToList(), Add(those));
    }

    private static List<StocktakeReportKindDto> Kinds(List<Row> rows) =>
        rows
            .Where(r => r.Result != StocktakeRollResult.NotInStock)
            .GroupBy(r => (r.Roll.GeneralCode, r.Roll.TypeName, r.Roll.ColorName))
            .Select(g => new StocktakeReportKindDto(
                g.Key.GeneralCode,
                g.Key.TypeName,
                g.Key.ColorName,
                Add(g.Where(WasThere)),
                Add(g.Where(IsTakenOut)),
                Add(g.Where(IsPutBack)),
                Add(g.Where(Stays))))
            .ToList();
}
