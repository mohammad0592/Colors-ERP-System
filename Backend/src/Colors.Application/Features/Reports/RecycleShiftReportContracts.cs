using Colors.Application.Common.Models;

namespace Colors.Application.Features.Reports;

// The recycler's report for one shift (specification section 19.68): every container it
// filled, as the extruder's lists every roll. Every figure is read from records that
// already exist; nothing here is stored.

/// <summary>One container of recycled material filled on the shift.</summary>
public sealed record RecycleReportContainerDto(
    // Empty on a record from before containers had codes (section 19.48).
    string Code,
    string? ColorName,
    decimal Weight,
    // What is still in it today, not at the end of the shift. Null on a record from before
    // containers, which was never a thing on the floor with something left in it.
    decimal? RemainingWeight,
    DateTimeOffset RecordedAt,
    string RecordedByName,
    string? Notes);

/// <summary>The shift's containers of one colour.</summary>
public sealed record RecycleReportColourDto(
    string? ColorName,
    int Containers,
    decimal Weight);

public sealed record RecycleShiftReportDto(
    int ShiftReportId,
    DateOnly ProductionDate,
    string ShiftName,
    string Status,
    string LineName,
    string? OperatorName,
    string? OperatorEmployeeNumber,
    // "HH:mm"
    string? ProductionStartTime,
    string? ProductionEndTime,
    decimal? DowntimeHours,
    decimal? ActualProductionHours,
    IReadOnlyList<string> Workers,
    IReadOnlyList<string> Trainees,
    string? Notes,
    IReadOnlyList<RecycleReportContainerDto> Containers,
    decimal TotalWeight,
    IReadOnlyList<RecycleReportColourDto> Colours);

public interface IRecycleShiftReportService
{
    Task<Result<RecycleShiftReportDto>> GetAsync(
        int shiftReportId,
        CancellationToken cancellationToken = default);
}

/// <summary>The report as an Excel file. The spreadsheet library lives in Infrastructure.</summary>
public interface IRecycleShiftReportExcel
{
    /// <param name="report">The report as the screen shows it.</param>
    /// <param name="utcOffset">The browser's own clock against UTC; the server knows no
    /// time zone.</param>
    byte[] Build(RecycleShiftReportDto report, TimeSpan utcOffset);
}
