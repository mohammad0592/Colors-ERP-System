using Colors.Application.Common.Models;
using Colors.Application.Features.Packaging;
using Colors.Domain.Entities.Shifts;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Packaging;

/// <summary>
/// The packing given to the lines. Specification sections 10 and 19.38.
///
/// Packing used to be worked out from production and recorded by the thermo operator at
/// the end of the shift. It now leaves the store on a packing ticket from Inventory
/// Manager - P, like the raw material on its ticket, and what the line did not use comes
/// back on it. So this only reads: the store decides what went out, and the line's
/// Packaging screen and its report show it.
/// </summary>
public class PackagingService(ColorsDbContext db) : IPackagingService
{
    public async Task<IReadOnlyList<PackingIssuedDto>> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        // One shift is open at a time, which the database enforces. The lines shown are the
        // ones that pack — the thermo — read off the line's flag, never its name.
        var lines = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .Where(l => l.ShiftReport.Status == ShiftReportStatus.Open && l.ProductionLine.FormsBags)
            .OrderBy(l => l.ProductionLine.Name)
            .ToListAsync(cancellationToken);

        var result = new List<PackingIssuedDto>();
        foreach (var line in lines)
        {
            result.Add(await IssuedToAsync(line, cancellationToken));
        }

        return result;
    }

    public async Task<Result<PackingIssuedDto>> GetForLineAsync(
        int shiftLineId,
        CancellationToken cancellationToken = default)
    {
        var line = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .FirstOrDefaultAsync(l => l.Id == shiftLineId, cancellationToken);

        return line is null
            ? Result<PackingIssuedDto>.Failure(
                ErrorCode.NotFound,
                "That line is not part of a shift.",
                "shift.lineNotOnShift")
            : Result<PackingIssuedDto>.Success(await IssuedToAsync(line, cancellationToken));
    }

    /// <summary>
    /// Every packing ticket to the line, summed by material. A cancelled ticket was issued
    /// by mistake and used nothing, so it is listed but left out of the figures.
    /// </summary>
    private async Task<PackingIssuedDto> IssuedToAsync(ShiftLine line, CancellationToken cancellationToken)
    {
        var tickets = await db.MaterialIssueTickets
            .Include(t => t.Lines).ThenInclude(l => l.Material).ThenInclude(m => m.BaseUnit)
            .Where(t => t.ShiftLineId == line.Id)
            // Packing: no raw material on it (section 19.38).
            .Where(t => !t.Lines.Any(l => l.Material.Category.IssuedOnTickets))
            .OrderBy(t => t.TicketNumber)
            .ToListAsync(cancellationToken);

        var userIds = tickets.Select(t => t.IssuedByUserId).Distinct().ToList();
        var names = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        var materials = tickets
            .Where(t => t.Status != IssueTicketStatus.Cancelled)
            .SelectMany(t => t.Lines)
            .GroupBy(l => l.MaterialId)
            .Select(g =>
            {
                var material = g.First().Material;
                var issued = g.Sum(l => l.IssuedQuantity);
                var returned = g.Sum(l => l.ReturnedQuantity);
                var issuedCount = PackingFigures.Sum(g.Select(l => l.IssuedCount));
                var returnedCount = PackingFigures.Sum(g.Select(l => l.ReturnedCount));
                var issuedWeight = PackingFigures.Sum(g.Select(l => l.IssuedWeight));
                var returnedWeight = PackingFigures.Sum(g.Select(l => l.ReturnedWeight));
                return new PackingIssuedMaterialDto(
                    material.Id,
                    material.Code,
                    material.Name,
                    material.BaseUnit.Symbol,
                    issued,
                    returned,
                    issued - returned,
                    issuedCount,
                    returnedCount,
                    PackingFigures.Used(issuedCount, returnedCount),
                    issuedWeight,
                    returnedWeight,
                    PackingFigures.Used(issuedWeight, returnedWeight));
            })
            .OrderBy(m => m.MaterialName)
            .ToList();

        return new PackingIssuedDto(
            line.Id,
            line.ProductionLine.Name,
            line.ShiftReport.Shift.Name,
            line.ShiftReport.ProductionDate,
            materials,
            tickets
                .Select(t => new PackingTicketDto(
                    t.Id,
                    t.TicketNumber,
                    t.Status.ToString(),
                    names.GetValueOrDefault(t.IssuedByUserId, "—"),
                    t.CreatedAt))
                .ToList());
    }
}
