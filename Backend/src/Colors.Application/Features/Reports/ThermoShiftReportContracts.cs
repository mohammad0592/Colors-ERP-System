using Colors.Application.Common.Models;

namespace Colors.Application.Features.Reports;

// The thermoforming line's daily report — the paper form headed "Daily Production
// Report for the Forming Department" (تقرير الإنتاج اليومي لقسم التشكيل), one per shift.
// Every figure is read from records that already exist; nothing here is stored.

/// <summary>One roll formed on the shift, as a row of the form.</summary>
public sealed record ThermoReportRollDto(
    string RollCode,
    string ColorName,
    decimal? RollWeight,
    decimal? RollLength,
    decimal? AverageThickness,
    int? TotalTimeMinutes,
    string? ProductName,
    // What one bag of the product holds — the 250 or 500 the form multiplies by.
    int? PiecesPerBag,
    // Null until the bags have been counted.
    int? BagCount,
    int? PieceCount,
    // Grams, as weighed. The paper form worked it out from the bag weight instead.
    decimal? PieceWeight,
    decimal? BagWeight,
    bool IsAbsorbent,
    decimal? AbsorbentPercentage,
    // The share of recycled material in the roll's recipe, when it has any.
    decimal? RecycledPercentage,
    // The shift the roll was made on at the extruder — often an earlier one.
    string RollShiftName,
    // Roll weight less the plates it made. Null until counted. For a roll worked more
    // than once, said on the run that finishes it, over the plates of every run.
    decimal? ScrapWeight,
    // Taken out unfinished, and why (section 19.23). Its weight is not given on this row:
    // a roll is weighed once, on the run that finishes it.
    bool LeftUnfinished = false,
    string? UnfinishedReason = null,
    // This run finished a roll that had been taken out unfinished before — worked twice.
    bool WorkedBefore = false);

/// <summary>One product's yield over the shift: what went in, what came out.</summary>
public sealed record ThermoReportProductDto(
    string ProductName,
    // The code printed on the bags — NOR500W, AB500B.
    string ProductCode,
    decimal RollWeight,
    int PieceCount,
    decimal ProductWeight,
    decimal ScrapWeight,
    // A share of the roll weight, 0–100. Null when no roll weight was counted.
    decimal? ScrapPercentage);

/// <summary>A pallet built on the shift.</summary>
public sealed record ThermoReportPalletDto(
    int PalletNumber,
    string Status,
    int BagCount,
    int? PiecesPerBag,
    int? PieceCount,
    string? ProductName,
    string? ColorName,
    // The rolls its bags came from.
    IReadOnlyList<string> RollCodes,
    // Its code, its name everywhere (section 19.42). The number above only orders the
    // rows and is never shown.
    string Barcode = "");

/// <summary>
/// A packing material the line was given on the shift by Inventory Manager - P: issued,
/// brought back, and so used (section 19.38).
/// </summary>
public sealed record ThermoReportPackagingDto(
    string MaterialName,
    string UnitSymbol,
    decimal Issued,
    decimal Returned,
    decimal Used,
    // The count and the weight, out, back and used (section 19.39) — the form's count and
    // weight rows. Null where none of its tickets gave that figure.
    decimal? IssuedCount = null,
    decimal? ReturnedCount = null,
    decimal? UsedCount = null,
    decimal? IssuedWeight = null,
    decimal? ReturnedWeight = null,
    decimal? UsedWeight = null);

public sealed record ThermoShiftReportDto(
    int ShiftReportId,
    DateOnly ProductionDate,
    string ShiftName,
    string Status,
    string LineName,
    string? OperatorName,
    string? OperatorEmployeeNumber,
    decimal? ElectricityStartMeter,
    decimal? ElectricityEndMeter,
    decimal? ElectricityUsed,
    decimal? CycleTimeSeconds,
    int? FeedDistanceMm,
    int? MachineSpeed,
    // "HH:mm"
    string? ProductionStartTime,
    string? ProductionEndTime,
    decimal? DowntimeHours,
    decimal? ActualProductionHours,
    IReadOnlyList<string> Workers,
    IReadOnlyList<string> Trainees,
    string? Notes,
    IReadOnlyList<ThermoReportRollDto> Rolls,
    decimal TotalRollWeight,
    int TotalBagCount,
    int TotalPieceCount,
    IReadOnlyList<ThermoReportProductDto> Products,
    IReadOnlyList<ThermoReportPalletDto> Pallets,
    // False while Inventory Manager - P has issued the line no packing this shift.
    bool PackingIssued,
    IReadOnlyList<ThermoReportPackagingDto> Packaging);

/// <summary>The thermoforming report for one shift.</summary>
public interface IThermoShiftReportService
{
    Task<Result<ThermoShiftReportDto>> GetAsync(
        int shiftReportId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Writes the report into the factory's own Excel form, so the file looks like the paper
/// it replaces. Declared here; the spreadsheet library lives in Infrastructure.
/// </summary>
public interface IThermoShiftReportExcel
{
    byte[] Build(ThermoShiftReportDto report);
}
