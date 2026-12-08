using System.Globalization;
using Colors.Application.Common.Models;
using Colors.Application.Features.Reports;
using Colors.Domain.Common;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.MasterData;
using Colors.Infrastructure.Services.Packaging;
using Colors.Infrastructure.Services.Thermo;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Reports;

/// <summary>
/// The thermoforming line's report for one shift — the paper form the factory filled in
/// by hand, read from what the system already holds (specification section 13).
///
/// Nothing is typed again here. The rolls are the thermo runs of the shift's forming
/// line, the pallets those built on it, the packaging what was recorded at its end, and
/// the times, crew and notes what the line's operator entered for it.
///
/// Work does not always fit inside one shift (section 19.51). A roll still forming when the
/// shift ends goes on into the next: each shift shows the bags counted on it, and the roll's
/// weight and scrap are said on the shift it finishes on. A pallet still being built goes on
/// filling on the next: each shift shows the bags put on it then. Both say where they came
/// from or went, so the two reports add up to the work and nothing is counted twice.
/// </summary>
public class ThermoShiftReportService(ColorsDbContext db) : IThermoShiftReportService
{
    public async Task<Result<ThermoShiftReportDto>> GetAsync(
        int shiftReportId,
        CancellationToken cancellationToken = default)
    {
        var report = await db.ShiftReports
            .Include(r => r.Shift)
            .Include(r => r.Lines).ThenInclude(l => l.ProductionLine)
            .Include(r => r.Lines).ThenInclude(l => l.Workers).ThenInclude(w => w.StaffMember)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == shiftReportId, cancellationToken);

        if (report is null)
        {
            return Result<ThermoShiftReportDto>.Failure(
                ErrorCode.NotFound, "This shift does not exist.", "shift.notFound");
        }

        // The forming line, by what it does rather than what it is called.
        var line = report.Lines.FirstOrDefault(l => l.ProductionLine.FormsBags);
        if (line is null)
        {
            return Result<ThermoShiftReportDto>.Failure(
                ErrorCode.NotFound,
                "The thermoforming line did not run on this shift.",
                "reports.noThermoLine");
        }

        // The rolls carried out of this shift still forming (section 19.51): they moved to the
        // next shift, but went in here and may have had bags counted here.
        var carriedOutIds = await db.ThermoRunCarryOvers
            .Where(c => c.FromShiftLineId == line.Id)
            .Select(c => c.ThermoProductionId)
            .ToListAsync(cancellationToken);

        var runs = await db.ThermoProductions
            .Where(p => p.ShiftLineId == line.Id || carriedOutIds.Contains(p.Id))
            .Include(p => p.Roll).ThenInclude(r => r.Color)
            .Include(p => p.Roll).ThenInclude(r => r.TestReport)
            .Include(p => p.Roll).ThenInclude(r => r.Batch).ThenInclude(b => b.ShiftLine)
                .ThenInclude(l => l.ShiftReport).ThenInclude(s => s.Shift)
            .Include(p => p.Roll).ThenInclude(r => r.RecipeVersion).ThenInclude(v => v.Family)
            .Include(p => p.Roll).ThenInclude(r => r.RecipeVersion).ThenInclude(v => v.Ingredients)
                .ThenInclude(i => i.Material)
            .Include(p => p.TestReport).ThenInclude(t => t!.Product)
            .Include(p => p.Roll).ThenInclude(r => r.Product)
            .AsSplitQuery()
            .OrderBy(p => p.StartedAt)
            .ToListAsync(cancellationToken);

        var earlier = await UnfinishedRuns.ForRollsAsync(db, runs.Select(p => p.RollId), cancellationToken);
        var productCodes = await ProductCodeBook.LoadAsync(db, cancellationToken);

        // Where each roll came from and went (section 19.51), and the bags counted on this
        // shift — a carried roll's count is split between the shifts it formed on.
        var runIds = runs.Select(p => p.Id).ToList();
        var carries = await db.ThermoRunCarryOvers
            .Where(c => runIds.Contains(c.ThermoProductionId))
            .ToListAsync(cancellationToken);
        var bagsHere = await db.ProducedBags
            .Where(b => runIds.Contains(b.ThermoProductionId)
                        && b.ShiftLineId == line.Id
                        && b.Status != ProducedBagStatus.Cancelled)
            .GroupBy(b => b.ThermoProductionId)
            .Select(g => new { RunId = g.Key, Bags = g.Count(), Pieces = g.Sum(b => b.PieceCount) })
            .ToDictionaryAsync(g => g.RunId, cancellationToken);
        var labels = await ShiftLabelsAsync(
            carries.SelectMany(c => new[] { c.FromShiftLineId, c.ToShiftLineId }), cancellationToken);

        var rolls = runs
            .Select(p =>
            {
                var here = bagsHere.GetValueOrDefault(p.Id);
                var from = carries.FirstOrDefault(c => c.ThermoProductionId == p.Id && c.ToShiftLineId == line.Id);
                var to = carries.FirstOrDefault(c => c.ThermoProductionId == p.Id && c.FromShiftLineId == line.Id);
                return ToRollRow(
                    p,
                    earlier[p.RollId],
                    isHere: p.ShiftLineId == line.Id,
                    bagsHere: here?.Bags ?? 0,
                    piecesHere: here?.Pieces ?? 0,
                    carriedFrom: from is null ? null : labels.GetValueOrDefault(from.FromShiftLineId),
                    carriedTo: to is null ? null : labels.GetValueOrDefault(to.ToShiftLineId));
            })
            .ToList();

        // The rolls whose run is on this shift — finished here, or still forming here. A roll
        // carried on to the next shift is weighed there.
        var ownRuns = runs.Where(p => p.ShiftLineId == line.Id).ToList();

        // Closed counts only (section 19.35): bags entered while a roll still runs are real,
        // and its row shows them, but the yield waits for the whole count.
        var counted = ownRuns
            .Where(p => p.TestReport?.CountClosedAt is not null && p.Roll.Weight is not null)
            .ToList();

        // One line per product, as the form's yield block has. Only counted rolls: a roll
        // still in the machine has a weight but no plates yet, and counting it would read
        // as the whole roll lost.
        //
        // And only the runs that finished their roll (section 19.23). A roll taken out
        // unfinished is weighed once, when it is finished, so its yield is said there —
        // its weight against the plates of every run it went through.
        var products = counted
            .Where(p => !p.LeftUnfinished)
            .GroupBy(p => p.TestReport!.ProductId)
            .Select(g =>
            {
                var product = g.First().TestReport!.Product;
                var rollWeight = g.Sum(p => p.Roll.Weight!.Value);
                var pieces = g.Sum(p => p.TestReport!.PieceCount + earlier[p.RollId].Pieces);
                var productWeight = Math.Round(
                    g.Sum(p => (p.TestReport!.PieceCount * p.TestReport.PieceWeight / 1000m)
                               + (earlier[p.RollId].PlatesKg ?? 0m)), 3);
                var scrap = Math.Round(rollWeight - productWeight, 3);
                var codes = g
                    .Select(p => productCodes.For(
                        product.Id, p.Roll.ColorId, product.IsAbsorbent, product.PiecesPerBag, p.Roll.Color.Code))
                    .Distinct()
                    .Order();

                return new ThermoReportProductDto(
                    product.Name,
                    string.Join(" / ", codes),
                    rollWeight,
                    pieces,
                    productWeight,
                    scrap,
                    rollWeight == 0 ? null : Math.Round(scrap / rollWeight * 100m, 1));
            })
            .OrderBy(p => p.ProductName)
            .ToList();

        var pallets = await PalletsAsync(line.Id, report.Status == ShiftReportStatus.Closed, cancellationToken);
        var packaging = await PackagingAsync(line.Id, cancellationToken);

        var userIds = line.Workers.Where(w => w.UserId is not null).Select(w => w.UserId!.Value)
            .Concat(line.OperatorUserId is null ? [] : [line.OperatorUserId.Value])
            .Distinct()
            .ToList();
        var people = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new { u.FullName, u.EmployeeNumber }, cancellationToken);

        var operatorPerson = line.OperatorUserId is null
            ? null
            : people.GetValueOrDefault(line.OperatorUserId.Value);

        string NameOf(int id) => people.GetValueOrDefault(id)?.FullName ?? "—";

        return Result<ThermoShiftReportDto>.Success(new ThermoShiftReportDto(
            report.Id,
            report.ProductionDate,
            report.Shift.Name,
            report.Status.ToString(),
            line.ProductionLine.Name,
            operatorPerson?.FullName,
            operatorPerson?.EmployeeNumber,
            report.ElectricityStartMeter,
            report.ElectricityEndMeter,
            report.ElectricityUsed,
            line.CycleTimeSeconds,
            line.FeedDistanceMm,
            line.MachineSpeed,
            Format(line.ProductionStartTime),
            Format(line.ProductionEndTime),
            line.DowntimeHours,
            line.ActualProductionHours,
            // A staff member with no account brings his own name (section 19.19).
            line.Workers.Where(w => !w.IsTrainee).Select(w => w.StaffMember?.FullName ?? NameOf(w.UserId ?? 0)).Order().ToList(),
            line.Workers.Where(w => w.IsTrainee).Select(w => w.StaffMember?.FullName ?? NameOf(w.UserId ?? 0)).Order().ToList(),
            line.Notes,
            rolls,
            // Every roll that went in, as the form's own total adds them — each roll once:
            // a roll taken out unfinished is weighed on the run that finishes it
            // (section 19.23), and one carried on to the next shift is weighed there
            // (section 19.51). The yield block below takes only the counted ones.
            ownRuns.Where(p => !p.LeftUnfinished).Sum(p => p.Roll.Weight ?? 0m),
            // The bags counted on this shift, whichever roll they came from — a roll that
            // formed across two shifts gives each the bags counted on it (section 19.51).
            bagsHere.Values.Sum(b => b.Bags),
            bagsHere.Values.Sum(b => b.Pieces),
            products,
            pallets,
            packaging.Count > 0,
            packaging));
    }

    private static ThermoReportRollDto ToRollRow(
        Domain.Entities.Production.ThermoProduction run,
        UnfinishedRuns.EarlierWork earlier,
        bool isHere,
        int bagsHere,
        int piecesHere,
        string? carriedFrom,
        string? carriedTo)
    {
        var roll = run.Roll;
        var count = run.TestReport;
        var product = count?.Product ?? roll.Product;

        // Formed across shifts: this row's bags are the ones counted here, and the roll is
        // weighed — its scrap said — only on the shift it finishes on (section 19.51).
        var carried = carriedFrom is not null || carriedTo is not null;
        var weighedHere = isHere && !run.LeftUnfinished;

        // The recycled share of the mix, read off the material's flag rather than its
        // name. Most recipes have none, and then the column says so.
        var recycled = roll.RecipeVersion.Ingredients
            .Where(i => i.Material.IsRecycledOutput)
            .Sum(i => (decimal?)i.TargetPercentage);

        return new ThermoReportRollDto(
            roll.RollCode,
            roll.Color.Name,
            // Weighed once, on the run that finishes the roll (section 19.23) — on the shift
            // it finishes on, when it was carried over (section 19.51).
            weighedHere ? roll.Weight : null,
            roll.Length,
            roll.TestReport?.AverageThickness,
            isHere ? run.TotalTimeMinutes : null,
            product?.Name,
            product?.PiecesPerBag,
            count is null ? null : carried ? bagsHere : count.BagCount,
            count is null ? null : carried ? piecesHere : count.PieceCount,
            count?.PieceWeight,
            count?.BagWeight,
            roll.RecipeVersion.Family.IsAbsorbent,
            count is null || !roll.RecipeVersion.Family.IsAbsorbent ? null : count.AbsorbentPercentage,
            recycled is null or 0 ? null : recycled,
            roll.Batch.ShiftLine.ShiftReport.Shift.Name,
            isHere ? ThermoScrap.For(run, earlier.PlatesKg) : null,
            run.LeftUnfinished,
            run.UnfinishedReason,
            !run.LeftUnfinished && earlier.Runs > 0,
            run.FinishedAt is null,
            carriedFrom,
            carriedTo,
            carried ? count?.BagCount : null);
    }

    /// <summary>
    /// The pallets built on the line this shift, cancelled ones left out: those started here,
    /// and those started on an earlier shift that had bags put on them during this one
    /// (section 19.51).
    /// </summary>
    private async Task<IReadOnlyList<ThermoReportPalletDto>> PalletsAsync(
        int shiftLineId,
        bool shiftClosed,
        CancellationToken cancellationToken)
    {
        var pallets = await db.WoodenPallets
            .Where(p => p.CancelledAt == null
                        && (p.ShiftLineId == shiftLineId
                            || p.Assignments.Any(a => a.ShiftLineId == shiftLineId && a.ReversedAt == null)))
            .Include(p => p.Product)
            .Include(p => p.Color)
            .Include(p => p.Assignments).ThenInclude(a => a.ProducedBag)
                .ThenInclude(b => b.ThermoProduction).ThenInclude(t => t.Roll)
            .AsSplitQuery()
            .OrderBy(p => p.PalletNumber)
            .ToListAsync(cancellationToken);

        var palletIds = pallets.Select(p => p.Id).ToList();
        var codes = await db.Barcodes
            .Where(b => b.ObjectType == BarcodeObjectType.Pallet && palletIds.Contains(b.ObjectId) && b.IsActive)
            .ToDictionaryAsync(b => b.ObjectId, b => b.Value, cancellationToken);

        var labels = await ShiftLabelsAsync(
            pallets.Select(p => p.ShiftLineId)
                .Concat(pallets.SelectMany(p => p.Assignments).Select(a => a.ShiftLineId)),
            cancellationToken);

        var closerIds = pallets.Where(p => p.ClosedByUserId != null).Select(p => p.ClosedByUserId!.Value).Distinct().ToList();
        var closers = await db.Set<ApplicationUser>()
            .Where(u => closerIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        return pallets
            .Select(p =>
            {
                var bags = p.Assignments.Where(a => a.IsActive).ToList();
                var here = bags.Where(a => a.ShiftLineId == shiftLineId).ToList();
                var perBag = p.Product?.PiecesPerBag;

                // Carried on: bags went on it on a later shift. Still being built: this shift
                // has ended and nothing yet says where it went.
                var lastHere = here.Count == 0 ? p.CreatedAt : here.Max(a => a.AssignedAt);
                var later = bags
                    .Where(a => a.ShiftLineId != shiftLineId && a.AssignedAt > lastHere)
                    .OrderBy(a => a.AssignedAt)
                    .FirstOrDefault();
                var building = p.Status is PalletStatus.Empty or PalletStatus.Opened;

                // Closed short of full, and not filled since (section 19.21).
                var closedNotFull = p.ClosedAt is not null && p.CompletedAt is null;

                return new ThermoReportPalletDto(
                    p.PalletNumber,
                    p.Status.ToString(),
                    bags.Count,
                    perBag,
                    perBag is null ? null : bags.Sum(a => a.ProducedBag.PieceCount),
                    p.Product?.Name,
                    p.Color?.Name,
                    bags.Select(a => a.ProducedBag.ThermoProduction.Roll.RollCode)
                        .Distinct()
                        .Order()
                        .ToList(),
                    codes.GetValueOrDefault(p.Id, "—"),
                    here.Count,
                    perBag is null ? null : here.Sum(a => a.ProducedBag.PieceCount),
                    p.ShiftLineId == shiftLineId ? null : labels.GetValueOrDefault(p.ShiftLineId),
                    later is null ? null : labels.GetValueOrDefault(later.ShiftLineId),
                    shiftClosed && building && later is null,
                    closedNotFull,
                    closedNotFull && p.ClosedByUserId is not null
                        ? closers.GetValueOrDefault(p.ClosedByUserId.Value)
                        : null,
                    closedNotFull ? p.ClosedAt : null);
            })
            .ToList();
    }

    /// <summary>"A · 07/09/2026" for each line of a shift — what a carried roll or pallet names.</summary>
    private async Task<Dictionary<int, string>> ShiftLabelsAsync(
        IEnumerable<int> shiftLineIds,
        CancellationToken cancellationToken)
    {
        var wanted = shiftLineIds.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        var lines = await db.ShiftLines
            .Where(l => wanted.Contains(l.Id))
            .Select(l => new { l.Id, l.ShiftReport.Shift.Name, l.ShiftReport.ProductionDate })
            .ToListAsync(cancellationToken);

        return lines.ToDictionary(
            l => l.Id,
            l => $"{l.Name} · {l.ProductionDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}");
    }

    /// <summary>
    /// The packing Inventory Manager - P issued the line this shift, by material: what went
    /// out, what came back, and so what was used (section 19.38). A cancelled ticket was a
    /// mistake and used nothing, so it is left out.
    /// </summary>
    private async Task<IReadOnlyList<ThermoReportPackagingDto>> PackagingAsync(
        int shiftLineId,
        CancellationToken cancellationToken)
    {
        var lines = await db.MaterialIssueTicketLines
            .Where(l => db.MaterialIssueTickets.Any(t => t.Id == l.TicketId
                                                         && t.ShiftLineId == shiftLineId
                                                         && t.Status != IssueTicketStatus.Cancelled))
            .Where(l => !l.Material.Category.IssuedOnTickets)
            .Select(l => new
            {
                l.Material.Name,
                l.Material.BaseUnit.Symbol,
                l.IssuedQuantity,
                l.ReturnedQuantity,
                l.IssuedCount,
                l.ReturnedCount,
                l.IssuedWeight,
                l.ReturnedWeight,
            })
            .ToListAsync(cancellationToken);

        return lines
            .GroupBy(l => new { l.Name, l.Symbol })
            .Select(g =>
            {
                var issuedCount = PackingFigures.Sum(g.Select(l => l.IssuedCount));
                var returnedCount = PackingFigures.Sum(g.Select(l => l.ReturnedCount));
                var issuedWeight = PackingFigures.Sum(g.Select(l => l.IssuedWeight));
                var returnedWeight = PackingFigures.Sum(g.Select(l => l.ReturnedWeight));
                return new ThermoReportPackagingDto(
                    g.Key.Name,
                    g.Key.Symbol,
                    g.Sum(l => l.IssuedQuantity),
                    g.Sum(l => l.ReturnedQuantity),
                    g.Sum(l => l.IssuedQuantity - l.ReturnedQuantity),
                    issuedCount,
                    returnedCount,
                    PackingFigures.Used(issuedCount, returnedCount),
                    issuedWeight,
                    returnedWeight,
                    PackingFigures.Used(issuedWeight, returnedWeight));
            })
            .OrderBy(p => p.MaterialName)
            .ToList();
    }

    private static string? Format(TimeOnly? time) =>
        time?.ToString("HH:mm", CultureInfo.InvariantCulture);
}
