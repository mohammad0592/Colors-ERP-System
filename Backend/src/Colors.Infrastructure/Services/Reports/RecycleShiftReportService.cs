using System.Globalization;
using Colors.Application.Common.Models;
using Colors.Application.Features.Reports;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Recycler;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Reports;

/// <summary>
/// The recycler's report for one shift — every container it filled, with the line's times,
/// crew and notes (specification section 19.68). The same shape as the extruder's and the
/// thermo's, so the three lines of a shift are read the same way.
///
/// Leftover recycled material weighed back in from a ticket also goes into a container
/// (section 19.48), but the recycler did not make it, so it is not here.
/// </summary>
public class RecycleShiftReportService(ColorsDbContext db) : IRecycleShiftReportService
{
    public async Task<Result<RecycleShiftReportDto>> GetAsync(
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
            return Result<RecycleShiftReportDto>.Failure(
                ErrorCode.NotFound, "This shift does not exist.", "shift.notFound");
        }

        // The recycler, by what it does rather than what it is called.
        var line = report.Lines.FirstOrDefault(l => l.ProductionLine.Recycles);
        if (line is null)
        {
            return Result<RecycleShiftReportDto>.Failure(
                ErrorCode.NotFound,
                "The recycler did not run on this shift.",
                "reports.noRecyclerLine");
        }

        var containers = await db.RecycledContainers
            .Where(c => c.ShiftLineId == line.Id)
            .Include(c => c.Color)
            .OrderBy(c => c.RecordedAt)
            .ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var codes = await ContainerLabels.CodesAsync(db, containers.Select(c => c.Id), cancellationToken);
        var still = await ContainerTrail.StillInAsync(db, containers, cancellationToken);

        var userIds = containers.Select(c => c.RecordedByUserId)
            .Concat(line.Workers.Select(w => w.UserId).OfType<int>())
            .Concat(line.OperatorUserId is { } operatorId ? [operatorId] : Array.Empty<int>())
            .Distinct()
            .ToList();
        var people = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new { u.FullName, u.EmployeeNumber }, cancellationToken);
        string NameOf(int id) => people.GetValueOrDefault(id)?.FullName ?? "—";

        // A staff member with no account brings his own name (section 19.19).
        List<string> Crew(bool trainees) => line.Workers
            .Where(w => w.IsTrainee == trainees)
            .Select(w => w.StaffMember?.FullName ?? NameOf(w.UserId ?? 0))
            .Order()
            .ToList();

        var operatorPerson = line.OperatorUserId is { } op ? people.GetValueOrDefault(op) : null;

        return Result<RecycleShiftReportDto>.Success(new RecycleShiftReportDto(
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
            Crew(trainees: false),
            Crew(trainees: true),
            line.Notes,
            containers
                .Select(c => new RecycleReportContainerDto(
                    codes.GetValueOrDefault(c.Id, string.Empty),
                    c.Color?.Name,
                    c.Weight,
                    c.ColorId is null ? null : still[c.Id],
                    c.RecordedAt,
                    NameOf(c.RecordedByUserId),
                    c.Notes))
                .ToList(),
            containers.Sum(c => c.Weight),
            containers
                .GroupBy(c => c.Color?.Name)
                .Select(g => new RecycleReportColourDto(g.Key, g.Count(), g.Sum(c => c.Weight)))
                .OrderByDescending(c => c.Weight)
                .ToList()));
    }

    private static string? Format(TimeOnly? time) =>
        time?.ToString("HH:mm", CultureInfo.InvariantCulture);
}
