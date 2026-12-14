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
    bool WorkedBefore = false,
    // Still in the machine when this shift ended, or now (section 19.51). Its weight and
    // scrap are said on the shift it finishes on.
    bool StillForming = false,
    // Carried over from the shift before, or on to the next — "A · 07/09/2026". The bags on
    // this row are the ones counted on this shift; RunBagCount is the roll's whole count.
    string? CarriedFromShift = null,
    string? CarriedToShift = null,
    int? RunBagCount = null);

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
    string Barcode = "",
    // The bags put on it during this shift, and their pieces (section 19.51). BagCount
    // above is everything on it; the two differ for a pallet built across shifts.
    int BagsThisShift = 0,
    int? PiecesThisShift = null,
    // Started on an earlier shift and carried into this one, or carried on into the next.
    string? CarriedFromShift = null,
    string? CarriedToShift = null,
    // Still being built when this shift ended, with nobody yet filling it on another.
    bool StillBeingBuilt = false,
    // Closed short of full (section 19.21): who closed it, and when.
    bool ClosedNotFull = false,
    string? ClosedByName = null,
    DateTimeOffset? ClosedAt = null);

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
/// it replaces, with a second sheet holding everything the screen shows that the form has
/// no box for (section 19.58). Declared here; the spreadsheet library lives in Infrastructure.
/// </summary>
public interface IThermoShiftReportExcel
{
    /// <param name="report">The report as the screen shows it.</param>
    /// <param name="utcOffset">The browser's own, so the times in the file read as the
    /// factory's clock — the server knows no time zone.</param>
    byte[] Build(ThermoShiftReportDto report, TimeSpan utcOffset = default);
}
