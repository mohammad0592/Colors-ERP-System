using System.Globalization;
using System.Linq.Expressions;
using Colors.Application.Common.Models;
using Colors.Application.Features.Reports;
using Colors.Domain.Entities.Shifts;
using Colors.Domain.Entities.System;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Reports;

/// <summary>
/// Which shifts, months and stocktakes there is a report of, and whether each has been deported to the
/// accounting system (specification section 19.73).
/// </summary>
public class DeportedReportService(ColorsDbContext db, TimeProvider timeProvider) : IDeportedReportService
{
    /// <summary>Who marked a report, and when.</summary>
    private sealed record Mark(DateTimeOffset At, string? ByName);

    public async Task<Result<IReadOnlyList<ReportShiftDto>>> GetShiftsAsync(
        ReportName report,
        CancellationToken cancellationToken = default)
    {
        if (WorkedBy(report) is not { } worked)
        {
            return Result<IReadOnlyList<ReportShiftDto>>.Failure(
                ErrorCode.ValidationFailed, "This report is not of a shift.", "reports.notOfAShift");
        }

        return Result<IReadOnlyList<ReportShiftDto>>.Success(
            await ShiftsAsync(report, db.ShiftReports.Where(worked), cancellationToken));
    }

    public async Task<IReadOnlyList<ReportMonthDto>> GetMonthsAsync(
        CancellationToken cancellationToken = default)
    {
        var months = await db.ShiftReports
            .GroupBy(r => new { r.ProductionDate.Year, r.ProductionDate.Month })
            .Select(g => new
            {
                g.Key.Year,
                g.Key.Month,
                NotClosed = g.Count(r => r.Status != ShiftReportStatus.Closed),
            })
            .ToListAsync(cancellationToken);

        var marks = (await MarksAsync(ReportName.Monthly, cancellationToken))
            .Where(m => m.Row.Month is not null)
            .ToDictionary(m => m.Row.Month!.Value, m => m.Mark);

        return months
            .Select(m =>
            {
                var first = new DateOnly(m.Year, m.Month, 1);
                var mark = marks.GetValueOrDefault(first);
                return new ReportMonthDto(first, m.NotClosed == 0 && IsOver(first), mark?.At, mark?.ByName);
            })
            .OrderByDescending(m => m.Month)
            .ToList();
    }

    public async Task<Result<ReportShiftDto>> SetShiftAsync(
        ReportName report,
        int shiftReportId,
        bool deported,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (WorkedBy(report) is not { } worked)
        {
            return Result<ReportShiftDto>.Failure(
                ErrorCode.ValidationFailed, "This report is not of a shift.", "reports.notOfAShift");
        }

        var one = db.ShiftReports.Where(r => r.Id == shiftReportId).Where(worked);
        var shift = (await ShiftsAsync(report, one, cancellationToken)).FirstOrDefault();
        if (shift is null)
        {
            return Result<ReportShiftDto>.Failure(
                ErrorCode.NotFound, "The line did not work on this shift.", "reports.lineDidNotWork");
        }

        // The figures of a shift still open, or reopened to be corrected, are not the ones
        // the accounts should have. Taking a mark back is always allowed.
        if (deported && !shift.IsFinished)
        {
            return Result<ReportShiftDto>.Failure(
                ErrorCode.ValidationFailed,
                "This shift is not closed yet, so its figures can still change. Deport the report once it is closed.",
                "reports.shiftNotClosed");
        }

        await SaveAsync(report, shiftReportId, month: null, deported, userId, cancellationToken);
        return Result<ReportShiftDto>.Success((await ShiftsAsync(report, one, cancellationToken))[0]);
    }

    public async Task<Result<ReportMonthDto>> SetMonthAsync(
        string month,
        bool deported,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (!DateOnly.TryParseExact(
                month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
        {
            return Result<ReportMonthDto>.Failure(
                ErrorCode.ValidationFailed, "Choose a month.", "reports.badMonth");
        }

        var worked = (await GetMonthsAsync(cancellationToken)).FirstOrDefault(m => m.Month == first);
        if (worked is null)
        {
            return Result<ReportMonthDto>.Failure(
                ErrorCode.NotFound, "No shift was worked in this month.", "reports.monthNotWorked");
        }

        if (deported && !worked.IsFinished)
        {
            return Result<ReportMonthDto>.Failure(
                ErrorCode.ValidationFailed,
                "This month is not finished. Deport its report once the month is over and all its shifts are closed.",
                "reports.monthNotFinished");
        }

        await SaveAsync(ReportName.Monthly, shiftReportId: null, first, deported, userId, cancellationToken);
        return Result<ReportMonthDto>.Success(
            (await GetMonthsAsync(cancellationToken)).First(m => m.Month == first));
    }

    public async Task<IReadOnlyList<ReportStocktakeDto>> GetStocktakesAsync(
        CancellationToken cancellationToken = default)
    {
        var stocktakes = await db.Stocktakes
            .Where(s => s.Status == StocktakeStatus.Applied && s.CountsRolls && s.AppliedAt != null)
            .OrderByDescending(s => s.Number)
            .Select(s => new { s.Id, s.Number, AppliedAt = s.AppliedAt!.Value })
            .ToListAsync(cancellationToken);

        var marks = (await MarksAsync(ReportName.Stocktake, cancellationToken))
            .Where(m => m.Row.StocktakeId is not null)
            .ToDictionary(m => m.Row.StocktakeId!.Value, m => m.Mark);

        return stocktakes
            .Select(s =>
            {
                var mark = marks.GetValueOrDefault(s.Id);
                return new ReportStocktakeDto(s.Id, s.Number, s.AppliedAt, true, mark?.At, mark?.ByName);
            })
            .ToList();
    }

    public async Task<Result<ReportStocktakeDto>> SetStocktakeAsync(
        int stocktakeId,
        bool deported,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if ((await GetStocktakesAsync(cancellationToken)).All(s => s.StocktakeId != stocktakeId))
        {
            return Result<ReportStocktakeDto>.Failure(
                ErrorCode.NotFound,
                "There is no report of this stocktake: it was not applied, or did not count the rolls.",
                "reports.noStocktake");
        }

        await SaveAsync(
            ReportName.Stocktake, shiftReportId: null, month: null, deported, userId, cancellationToken, stocktakeId);
        return Result<ReportStocktakeDto>.Success(
            (await GetStocktakesAsync(cancellationToken)).First(s => s.StocktakeId == stocktakeId));
    }

    /// <summary>
    /// The shifts a report's line worked, by what the line does rather than what it is
    /// called. Quality Control samples what comes off the thermo, so its shifts are the
    /// thermo's — including one it took no sample on, which is worth seeing. Null for the
    /// monthly report and a stocktake's, which are of no one shift.
    /// </summary>
    private static Expression<Func<ShiftReport, bool>>? WorkedBy(ReportName report) => report switch
    {
        ReportName.Extruder => r => r.Lines.Any(l => l.ProductionLine.MakesRolls),
        ReportName.Thermo or ReportName.Quality => r => r.Lines.Any(l => l.ProductionLine.FormsBags),
        ReportName.Recycle => r => r.Lines.Any(l => l.ProductionLine.Recycles),
        _ => null,
    };

    private async Task<List<ReportShiftDto>> ShiftsAsync(
        ReportName report,
        IQueryable<ShiftReport> shifts,
        CancellationToken cancellationToken)
    {
        var found = await shifts
            // Newest first, and the last shift of a day before its first.
            .OrderByDescending(r => r.ProductionDate)
            .ThenByDescending(r => r.Shift.StartTime)
            .ThenByDescending(r => r.Id)
            .Select(r => new { r.Id, r.ProductionDate, ShiftName = r.Shift.Name, r.Status })
            .ToListAsync(cancellationToken);

        var marks = (await MarksAsync(report, cancellationToken))
            .Where(m => m.Row.ShiftReportId is not null)
            .ToDictionary(m => m.Row.ShiftReportId!.Value, m => m.Mark);

        return found
            .Select(r =>
            {
                var mark = marks.GetValueOrDefault(r.Id);
                return new ReportShiftDto(
                    r.Id,
                    r.ProductionDate,
                    r.ShiftName,
                    r.Status == ShiftReportStatus.Closed,
                    mark?.At,
                    mark?.ByName);
            })
            .ToList();
    }

    private async Task<List<(DeportedReport Row, Mark Mark)>> MarksAsync(
        ReportName report,
        CancellationToken cancellationToken)
    {
        var rows = await db.DeportedReports
            .AsNoTracking()
            .Where(d => d.Report == report && d.IsDeported)
            .Select(d => new
            {
                Row = d,
                ByName = db.Set<ApplicationUser>()
                    .Where(u => u.Id == d.ChangedByUserId)
                    .Select(u => u.FullName)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return rows.Select(r => (r.Row, new Mark(r.Row.ChangedAt, r.ByName))).ToList();
    }

    private async Task SaveAsync(
        ReportName report,
        int? shiftReportId,
        DateOnly? month,
        bool deported,
        int userId,
        CancellationToken cancellationToken,
        int? stocktakeId = null)
    {
        Task<DeportedReport?> FindAsync() => db.DeportedReports.FirstOrDefaultAsync(
            d => d.Report == report && d.ShiftReportId == shiftReportId && d.Month == month
                 && d.StocktakeId == stocktakeId,
            cancellationToken);

        var row = await FindAsync();
        if (row is null)
        {
            if (!deported)
            {
                return;
            }

            row = new DeportedReport { Report = report, ShiftReportId = shiftReportId, Month = month, StocktakeId = stocktakeId };
            Set(row);
            db.DeportedReports.Add(row);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException)
            {
                // Somebody else ticked the same report in the same moment. Theirs stands,
                // and this one is the same answer; anything else that went wrong is not.
                db.Entry(row).State = EntityState.Detached;
                if (await FindAsync() is null)
                {
                    throw;
                }

                return;
            }
        }

        // Ticked again by somebody whose screen was old: who did it first is the record.
        if (row.IsDeported == deported)
        {
            return;
        }

        Set(row);
        await db.SaveChangesAsync(cancellationToken);

        void Set(DeportedReport mark)
        {
            mark.IsDeported = deported;
            mark.ChangedByUserId = userId;
            mark.ChangedAt = timeProvider.GetUtcNow();
        }
    }

    /// <summary>
    /// The server knows no time zone, so the month counts as over as soon as it is over
    /// anywhere. Early by a few hours at worst, and its shifts must all be closed as well.
    /// </summary>
    private bool IsOver(DateOnly month) =>
        DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime.AddHours(14)) >= month.AddMonths(1);
}
