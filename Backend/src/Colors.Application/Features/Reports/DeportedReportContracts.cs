using Colors.Application.Common.Models;
using Colors.Domain.Enums;

namespace Colors.Application.Features.Reports;

// Which shifts and months there is a report of, and whether each has been deported to the
// accounting system (specification section 19.73).

/// <summary>A shift the report's line worked.</summary>
public sealed record ReportShiftDto(
    int ShiftReportId,
    DateOnly ProductionDate,
    string ShiftName,
    // Its figures can still change until the shift is closed, so it cannot be deported yet.
    bool IsFinished,
    // Null while it has not been deported.
    DateTimeOffset? DeportedAt,
    string? DeportedByName);

/// <summary>A month the factory worked in.</summary>
public sealed record ReportMonthDto(
    // The first day of the month.
    DateOnly Month,
    // Over, with every shift in it closed.
    bool IsFinished,
    DateTimeOffset? DeportedAt,
    string? DeportedByName);

/// <summary>An applied stocktake that counted the rolls (section 19.84).</summary>
public sealed record ReportStocktakeDto(
    int StocktakeId,
    int Number,
    DateTimeOffset AppliedAt,
    // Always: a stocktake has no report until it is applied, and then it is closed for good.
    bool IsFinished,
    DateTimeOffset? DeportedAt,
    string? DeportedByName);

public sealed record SetDeportedRequest(bool Deported);

public interface IDeportedReportService
{
    /// <summary>
    /// The shifts the report's line worked, newest first. A shift the line stood still on
    /// has no report, so it is not here.
    /// </summary>
    Task<Result<IReadOnlyList<ReportShiftDto>>> GetShiftsAsync(
        ReportName report,
        CancellationToken cancellationToken = default);

    /// <summary>The months with a shift in them, newest first.</summary>
    Task<IReadOnlyList<ReportMonthDto>> GetMonthsAsync(CancellationToken cancellationToken = default);

    /// <summary>The applied stocktakes that counted the rolls, newest first.</summary>
    Task<IReadOnlyList<ReportStocktakeDto>> GetStocktakesAsync(CancellationToken cancellationToken = default);

    /// <summary>Marks one shift's report as deported, or takes the mark back.</summary>
    Task<Result<ReportShiftDto>> SetShiftAsync(
        ReportName report,
        int shiftReportId,
        bool deported,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>The same for a month's report. <c>month</c> is "2026-12".</summary>
    Task<Result<ReportMonthDto>> SetMonthAsync(
        string month,
        bool deported,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>The same for a stocktake's report.</summary>
    Task<Result<ReportStocktakeDto>> SetStocktakeAsync(
        int stocktakeId,
        bool deported,
        int userId,
        CancellationToken cancellationToken = default);
}
