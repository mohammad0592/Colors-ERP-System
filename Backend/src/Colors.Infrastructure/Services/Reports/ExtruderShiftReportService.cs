using System.Globalization;
using Colors.Application.Common.Models;
using Colors.Application.Features.Reports;
using Colors.Application.Features.ShiftReports;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Reports;

/// <summary>
/// The extruder's report for one shift — every roll made on it, with everything recorded
/// against each (specification section 13.1).
///
/// Nothing is typed again here. The rolls are the ones logged on the shift's extruder line,
/// whatever has happened to them since; the times, crew and notes are what the line's
/// operator entered for it.
/// </summary>
public class ExtruderShiftReportService(ColorsDbContext db) : IExtruderShiftReportService
{
    public async Task<Result<ExtruderShiftReportDto>> GetAsync(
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
            return Result<ExtruderShiftReportDto>.Failure(
                ErrorCode.NotFound, "This shift does not exist.", "shift.notFound");
        }

        // The extruder, by what it does rather than what it is called.
        var line = report.Lines.FirstOrDefault(l => l.ProductionLine.MakesRolls);
        if (line is null)
        {
            return Result<ExtruderShiftReportDto>.Failure(
                ErrorCode.NotFound,
                "The extruder did not run on this shift.",
                "reports.noExtruderLine");
        }

        var rolls = await db.Rolls
            .Where(r => r.Batch.ShiftLineId == line.Id)
            // A roll cancelled as logged by mistake was never made (section 19.27).
            .Where(r => r.Status != RollStatus.Cancelled)
            .Include(r => r.Batch)
            .Include(r => r.RecipeVersion).ThenInclude(v => v.Family)
            .Include(r => r.Color)
            .Include(r => r.Product)
            .Include(r => r.TestReport)
            .AsSplitQuery()
            .OrderBy(r => r.ProducedAt)
            .ToListAsync(cancellationToken);

        // Where each went: the thermo shift that formed it. Usually a later shift — rolls
        // wait in stock — so it is looked up, not assumed.
        var rollIds = rolls.Select(r => r.Id).ToList();
        var formed = (await db.ThermoProductions
                .Where(p => rollIds.Contains(p.RollId))
                .Select(p => new
                {
                    p.RollId,
                    p.StartedAt,
                    Finished = p.UnfinishedReason == null,
                    p.ShiftLine.ShiftReport.ProductionDate,
                    ShiftName = p.ShiftLine.ShiftReport.Shift.Name,
                })
                .ToListAsync(cancellationToken))
            .GroupBy(p => p.RollId)
            // The run that finished it, when one has; a roll taken out unfinished has only
            // been part-formed so far (section 19.23), and shows its latest run.
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(p => p.Finished).ThenByDescending(p => p.StartedAt).First());

        var userIds = rolls
            .SelectMany(r => new int?[] { r.ProducedByUserId, r.MeasuredByUserId, r.TestReport?.TestedByUserId })
            .Concat(line.Workers.Select(w => w.UserId))
            .Append(line.OperatorUserId)
            .OfType<int>()
            .Distinct()
            .ToList();
        var people = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new { u.FullName, u.EmployeeNumber }, cancellationToken);

        string NameOf(int id) => people.GetValueOrDefault(id)?.FullName ?? "—";
        string? NameOrNull(int? id) => id is null ? null : NameOf(id.Value);

        var rows = rolls
            .Select(r =>
            {
                var test = r.TestReport;
                var went = formed.GetValueOrDefault(r.Id);
                return new ExtruderReportRollDto(
                    r.RollNumber,
                    r.RollCode,
                    r.ProducedAt,
                    r.Batch.BatchNumber,
                    r.RecipeVersion.RecipeNumber,
                    r.RecipeVersion.Family.Name,
                    r.RecipeVersion.Family.IsAbsorbent,
                    r.Product?.Name,
                    r.Color.Name,
                    r.Status.ToString(),
                    r.Weight,
                    r.Length,
                    test?.PlateWeight,
                    test?.ThicknessRs,
                    test?.ThicknessRm,
                    test?.ThicknessLm,
                    test?.ThicknessLs,
                    test?.AverageThickness,
                    r.Product?.MinThickness,
                    r.Product?.MaxThickness,
                    test?.ThicknessInSpec,
                    test?.AbsorbencyDryWeight,
                    test?.AbsorbencyWetWeight,
                    test?.AbsorbencyPercentage,
                    test?.IsComplete(r.RecipeVersion.Family.IsAbsorbent) == true,
                    NameOf(r.ProducedByUserId),
                    NameOrNull(r.MeasuredByUserId),
                    NameOrNull(test?.TestedByUserId),
                    went?.ProductionDate,
                    went?.ShiftName,
                    r.Notes,
                    test?.Notes);
            })
            .ToList();

        // By recipe — the roll's type. The product is only named later, at the thermo.
        var recipes = rows
            .GroupBy(r => $"{r.RecipeNumber} — {r.RecipeFamilyName}")
            .Select(g =>
            {
                var tested = g.Where(r => r.AverageThickness is not null).ToList();
                return new ExtruderReportRecipeDto(
                    g.Key,
                    g.Count(),
                    g.Sum(r => r.Weight ?? 0m),
                    g.Sum(r => r.Length ?? 0m),
                    tested.Count == 0 ? null : Math.Round(tested.Average(r => r.AverageThickness!.Value), 3),
                    g.Count(r => r.ThicknessInSpec == false));
            })
            .OrderBy(p => p.RecipeName)
            .ToList();

        // A recipe chosen with no preset yet made nothing, and is not a way the machine ran.
        var setups = await db.ExtruderSetups
            .Where(s => s.ShiftLineId == line.Id && s.PresetId != null)
            .Include(s => s.RecipeVersion).ThenInclude(v => v.Family)
            .Include(s => s.Preset)
            .OrderBy(s => s.SetAt)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        var operatorPerson = line.OperatorUserId is null
            ? null
            : people.GetValueOrDefault(line.OperatorUserId.Value);

        return Result<ExtruderShiftReportDto>.Success(new ExtruderShiftReportDto(
            report.Id,
            report.ProductionDate,
            report.Shift.Name,
            report.Status.ToString(),
            line.ProductionLine.Name,
            operatorPerson?.FullName,
            operatorPerson?.EmployeeNumber,
            Format(line.ProductionStartTime),
            Format(line.ProductionEndTime),
            line.DowntimeHours,
            line.ActualProductionHours,
            // A staff member with no account brings his own name (section 19.19).
            line.Workers.Where(w => !w.IsTrainee).Select(w => w.StaffMember?.FullName ?? NameOf(w.UserId ?? 0)).Order().ToList(),
            line.Workers.Where(w => w.IsTrainee).Select(w => w.StaffMember?.FullName ?? NameOf(w.UserId ?? 0)).Order().ToList(),
            line.Notes,
            rolls.Select(r => r.Batch.BatchNumber).Distinct().Order().ToList(),
            rows,
            rows.Count,
            rows.Count(r => r.Weight is not null),
            rows.Count(r => r.TestComplete),
            rolls.Count(r => r.Status is not (RollStatus.NeedsTest or RollStatus.Scrapped)),
            rows.Count(r => r.ThicknessInSpec == false),
            rows.Sum(r => r.Weight ?? 0m),
            rows.Sum(r => r.Length ?? 0m),
            recipes,
            await RawIssuedAsync(line.Id, cancellationToken),
            line.HasExtruderSettings
                ? new ExtruderSettingsDto(
                    line.ExtruderPressure,
                    line.ExtruderAverageHeat,
                    line.ExtruderSpeed,
                    line.ExtruderTensionSpeed)
                : null,
            setups
                .Select(s => new ExtruderReportSetupDto(
                    s.SetAt,
                    s.RecipeVersion.RecipeNumber,
                    s.RecipeVersion.Family.Name,
                    s.Preset!.Name,
                    s.Pressure,
                    s.AverageHeat,
                    s.Speed,
                    s.TensionSpeed,
                    rolls.Where(r => r.ExtruderSetupId == s.Id).Select(r => r.RollNumber).ToList()))
                .ToList()));
    }

    /// <summary>
    /// The raw material Inventory Manager - R issued the line this shift, by material (section
    /// 19.38). A cancelled ticket was a mistake and used nothing, so it is left out.
    /// </summary>
    private async Task<IReadOnlyList<ExtruderReportIssuedDto>> RawIssuedAsync(
        int shiftLineId,
        CancellationToken cancellationToken)
    {
        var lines = await db.MaterialIssueTicketLines
            .Where(l => db.MaterialIssueTickets.Any(t => t.Id == l.TicketId
                                                         && t.ShiftLineId == shiftLineId
                                                         && t.Status != IssueTicketStatus.Cancelled))
            .Where(l => l.Material.Category.IssuedOnTickets)
            .Select(l => new
            {
                l.Material.Code,
                l.Material.Name,
                l.Material.BaseUnit.Symbol,
                l.IssuedQuantity,
                l.ReturnedQuantity,
            })
            .ToListAsync(cancellationToken);

        return lines
            .GroupBy(l => new { l.Code, l.Name, l.Symbol })
            .Select(g => new ExtruderReportIssuedDto(
                g.Key.Code,
                g.Key.Name,
                g.Key.Symbol,
                g.Sum(l => l.IssuedQuantity),
                g.Sum(l => l.ReturnedQuantity),
                g.Sum(l => l.IssuedQuantity - l.ReturnedQuantity)))
            .OrderBy(m => m.MaterialCode)
            .ToList();
    }

    private static string? Format(TimeOnly? time) =>
        time?.ToString("HH:mm", CultureInfo.InvariantCulture);
}
