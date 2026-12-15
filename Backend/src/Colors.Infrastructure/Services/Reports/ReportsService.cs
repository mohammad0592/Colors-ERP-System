using Colors.Application.Common.Models;
using Colors.Application.Features.Reports;
using Colors.Domain.Common;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Reports;

/// <summary>
/// Reports (specification section 13).
///
/// Every figure here is <b>read</b> from records that already exist. Nothing is stored,
/// so a report cannot disagree with the data underneath it — it <i>is</i> the data,
/// arranged.
/// </summary>
public class ReportsService(ColorsDbContext db) : IReportsService
{
    public async Task<Result<ShiftSummaryReportDto>> GetShiftSummaryAsync(
        int shiftReportId,
        CancellationToken cancellationToken = default)
    {
        var report = await db.ShiftReports
            .Include(r => r.Shift)
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == shiftReportId, cancellationToken);

        if (report is null)
        {
            return Result<ShiftSummaryReportDto>.Failure(
                ErrorCode.NotFound, "This shift does not exist.", "shift.notFound");
        }

        var lineIds = report.Lines.Select(l => l.Id).ToList();

        var supervisor = report.SupervisorUserId is null
            ? null
            : await db.Set<ApplicationUser>()
                .Where(u => u.Id == report.SupervisorUserId)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(cancellationToken);

        // What the extruder made.
        var made = await db.Rolls
            .Where(r => lineIds.Contains(r.Batch.ShiftLineId))
            .Where(r => r.Status != RollStatus.Cancelled)
            .Select(r => r.Weight)
            .ToListAsync(cancellationToken);

        // What the thermo formed, one row per counted run. Each carries its own plate
        // weight — the whole point of the summary, because a single shared figure would
        // quietly rewrite the loss (specification section 13).
        var runs = await db.ThermoTestReports
            .Where(t => lineIds.Contains(t.ThermoProduction.ShiftLineId))
            // Whole counts only: a roll still having bags entered would read as mostly lost
            // (section 19.35).
            .Where(t => t.CountClosedAt != null)
            .Select(t => new
            {
                t.ProductId,
                ProductName = t.Product.Name,
                t.BagCount,
                t.PieceCount,
                t.PieceWeight,
                RollWeight = t.ThermoProduction.Roll.Weight,
                t.ThermoProduction.RollId,
                Unfinished = t.ThermoProduction.UnfinishedReason != null,
            })
            .ToListAsync(cancellationToken);

        var earlier = await Colors.Infrastructure.Services.Thermo.UnfinishedRuns.ForRollsAsync(
            db, runs.Select(r => r.RollId), cancellationToken);

        var products = runs
            .GroupBy(r => new { r.ProductId, r.ProductName })
            .Select(g =>
            {
                // A roll is weighed once, on the run that finishes it (section 19.23). A
                // run that left its roll unfinished adds its bags and plates to what the
                // shift made, but not its roll's weight, and not a loss.
                var finishing = g.Where(r => !r.Unfinished).ToList();
                var rollWeight = finishing.Sum(r => r.RollWeight ?? 0m);

                // One shared formula with the thermo's own screen, so the summary can
                // never quietly disagree with the row the operator read it off — on a
                // roll worked twice, the roll's weight against the plates of every run.
                var loss = finishing.Sum(r =>
                    ThermoScrap.Between(r.RollWeight ?? 0m, r.PieceCount, r.PieceWeight)
                    - (earlier[r.RollId].PlatesKg ?? 0m));

                return new ShiftProductLineDto(
                    g.Key.ProductId,
                    g.Key.ProductName,
                    finishing.Count,
                    rollWeight,
                    g.Sum(r => r.BagCount),
                    g.Sum(r => r.PieceCount),
                    Math.Round(rollWeight - loss, 3),
                    Math.Round(loss, 3),
                    rollWeight == 0 ? null : Math.Round(loss / rollWeight * 100m, 2));
            })
            .OrderBy(p => p.ProductName)
            .ToList();

        var totalRollWeight = products.Sum(p => p.RollWeightUsed);
        var totalProductWeight = products.Sum(p => p.ProductWeight);

        var pallets = await db.WoodenPallets
            .Where(p => lineIds.Contains(p.ShiftLineId) && p.CancelledAt == null)
            .Select(p => p.CompletedAt)
            .ToListAsync(cancellationToken);

        var recycled = await db.RecycledContainers
            .Where(r => r.ShiftLineId != null && lineIds.Contains(r.ShiftLineId.Value))
            .SumAsync(r => (decimal?)r.Weight, cancellationToken) ?? 0m;

        return Result<ShiftSummaryReportDto>.Success(new ShiftSummaryReportDto(
            report.Id,
            report.ProductionDate,
            report.Shift.Name,
            report.Status.ToString(),
            supervisor,
            report.ElectricityUsed,
            made.Count,
            made.Sum(w => w ?? 0m),
            products.Sum(p => p.RollsUsed),
            totalRollWeight,
            products.Sum(p => p.BagCount),
            products.Sum(p => p.PieceCount),
            totalProductWeight,
            Math.Round(totalRollWeight - totalProductWeight, 3),
            totalRollWeight == 0
                ? null
                : Math.Round((totalRollWeight - totalProductWeight) / totalRollWeight * 100m, 2),
            pallets.Count,
            pallets.Count(c => c is not null),
            recycled,
            products));
    }
}
