using Colors.Application.Common.Models;
using Colors.Application.Features.Audit;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Audit;

/// <summary>
/// Reading the audit log (specification section 15).
///
/// Reading only, on purpose. Lines are written by the interceptor and by the refusal
/// path, and nothing anywhere edits or deletes one.
/// </summary>
public class AuditService(ColorsDbContext db) : IAuditService
{
    public async Task<Page<AuditEntryDto>> GetAsync(
        int? shiftReportId = null,
        IReadOnlyList<string>? objectTypes = null,
        bool refusalsOnly = false,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();
        var wantedTypes = objectTypes?.Where(t => t.Length > 0).ToList();

        var matching = db.AuditEntries
            .Where(e => shiftReportId == null || e.ShiftReportId == shiftReportId)
            .Where(e => wantedTypes == null || wantedTypes.Count == 0
                        || wantedTypes.Contains(e.ObjectType))
            .Where(e => !refusalsOnly || e.Result == AuditResult.Rejected);

        var total = await matching.CountAsync(cancellationToken);

        // Newest first: the question is almost always "what just happened". Lines written
        // in the same moment are told apart by id, which is part of the cursor.
        var after = Cursor.Decode(page.After, 2);
        var afterAt = after is null ? (DateTimeOffset?)null : Cursor.Moment(after[0]);
        var afterId = after?[1] ?? 0;

        var (lines, next) = await PageReader.ReadAsync(
            matching
                .Where(e => afterAt == null
                            || e.Timestamp < afterAt
                            || (e.Timestamp == afterAt && e.Id < afterId))
                .OrderByDescending(e => e.Timestamp)
                .ThenByDescending(e => e.Id),
            page,
            e => Cursor.Encode(Cursor.Of(e.Timestamp), e.Id),
            cancellationToken);

        var names = await NamesAsync(lines.Select(l => l.UserId), cancellationToken);
        var shifts = await ShiftsAsync(lines.Select(l => l.ShiftReportId), cancellationToken);

        var items = lines.Select(l => new AuditEntryDto(
            l.Id,
            l.UserId,
            l.UserId is null ? null : names.GetValueOrDefault(l.UserId.Value),
            l.ShiftReportId,
            l.ShiftReportId is null ? null : shifts.GetValueOrDefault(l.ShiftReportId.Value),
            l.Action,
            l.ObjectType,
            l.ObjectId,
            l.Result.ToString(),
            l.Details,
            l.Timestamp)).ToList();

        return new Page<AuditEntryDto>(items, next, total);
    }

    private async Task<Dictionary<int, string>> NamesAsync(
        IEnumerable<int?> ids,
        CancellationToken cancellationToken)
    {
        var wanted = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        // Read from the table rather than through Identity: a line about somebody who
        // has since left must still say who it was.
        return await db.Set<ApplicationUser>()
            .Where(u => wanted.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
    }

    private async Task<Dictionary<int, string>> ShiftsAsync(
        IEnumerable<int?> ids,
        CancellationToken cancellationToken)
    {
        var wanted = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        // The parts come back raw and are joined here. Letting the database turn the date
        // into text gives whatever format it prefers — which came out as 08/07/2026 for
        // the seventh of August, the one order this factory never uses.
        var shifts = await db.ShiftReports
            .Where(r => wanted.Contains(r.Id))
            .Select(r => new { r.Id, r.Shift.Name, r.ProductionDate })
            .ToListAsync(cancellationToken);

        return shifts.ToDictionary(
            r => r.Id,
            r => $"{r.Name} {r.ProductionDate:dd/MM/yyyy}");
    }
}
