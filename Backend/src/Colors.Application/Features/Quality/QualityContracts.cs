using Colors.Application.Common.Models;

namespace Colors.Application.Features.Quality;

// Shapes crossing the API for Quality Control. Specification section 19.46.

/// <summary>
/// One sample: what was measured, the range it was judged by, and the verdict.
/// <see cref="Failures"/> names what failed it — weight, cut, solid, colour — empty when
/// it passed.
/// </summary>
public sealed record QualitySampleDto(
    int Id,
    int SampleNumber,
    decimal PieceWeight,
    decimal MinPieceWeight,
    decimal MaxPieceWeight,
    string Cut,
    string Solid,
    string Colour,
    bool Passed,
    IReadOnlyList<string> Failures,
    string? Notes,
    string TakenByName,
    DateTimeOffset TakenAt);

/// <summary>
/// A roll on the thermo, as Quality Control sees it: what it is being made into, the
/// weight range that judges its samples, and the samples so far.
/// </summary>
public sealed record QualityRunDto(
    int RunId,
    string RollCode,
    string RollBarcode,
    string ColorName,
    int? ProductId,
    string? ProductName,
    // The product's range now. Null when it has none, and no sample can be judged.
    decimal? MinPieceWeight,
    decimal? MaxPieceWeight,
    string ProductionLineName,
    string ShiftName,
    DateOnly ProductionDate,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    // Still in the machine: samples can be taken. Out of it: they can only be read.
    bool InMachine,
    // The latest sample failed: the thermo shows a warning until one passes.
    bool HasWarning,
    IReadOnlyList<QualitySampleDto> Samples);

/// <summary>
/// The Quality Control screen: the rolls in the machine now, and the ones that came out on
/// the open shift, whose samples can still be read.
/// </summary>
public sealed record QualityBoardDto(
    IReadOnlyList<QualityRunDto> InMachine,
    IReadOnlyList<QualityRunDto> Finished);

/// <summary>
/// A sample taken. <c>Cut</c> and <c>Solid</c> are Bad, Acceptable or Good; <c>Colour</c>
/// is PureColor or MixColor. The weight is one piece, in grams.
/// </summary>
public sealed record TakeSampleRequest(
    decimal PieceWeight,
    string Cut,
    string Solid,
    string Colour,
    string? Notes = null);

/// <summary>A product and its piece-weight range, for the Master Data tab.</summary>
public sealed record QualityRangeDto(
    int ProductId,
    string ProductName,
    string? ArabicName,
    bool IsActive,
    decimal? MinPieceWeight,
    decimal? MaxPieceWeight);

/// <summary>A product's range set, or cleared with both null.</summary>
public sealed record SaveQualityRangeRequest(decimal? MinPieceWeight, decimal? MaxPieceWeight);

/// <summary>
/// What a run's latest sample says, for the thermo's warning (section 19.46). Null on a run
/// with no samples, or whose latest sample passed.
/// </summary>
public sealed record QualityWarningDto(int SampleNumber, IReadOnlyList<string> Failures, DateTimeOffset TakenAt);

/// <summary>
/// Quality Control (specification section 19.46).
///
/// Declared here, implemented in Infrastructure.
/// </summary>
/// <summary>Samples taken, and how many passed — for a shift, or one product on it.</summary>
public sealed record QualityTotalsDto(
    string? ProductName,
    int Samples,
    int Passed,
    int Failed,
    // Passed as a share of samples, 0–100. Null when nothing was sampled.
    decimal? PassRate);

/// <summary>
/// The Quality Control report for one shift (section 19.67): every sample taken on it, by
/// roll, with the totals overall and by product. A sample belongs to the shift its roll
/// was on when it was taken — a roll carried into the next shift brings its later samples
/// with it.
/// </summary>
public sealed record QualityShiftReportDto(
    int ShiftReportId,
    DateOnly ProductionDate,
    string ShiftName,
    string Status,
    QualityTotalsDto Totals,
    IReadOnlyList<QualityTotalsDto> Products,
    // Each roll with only the samples taken on this shift, in the order they were taken.
    IReadOnlyList<QualityRunDto> Rolls);

/// <summary>The report as an Excel file. The spreadsheet library lives in Infrastructure.</summary>
public interface IQualityShiftReportExcel
{
    /// <param name="report">The report as the screen shows it.</param>
    /// <param name="utcOffset">The browser's own clock against UTC; the server knows no
    /// time zone.</param>
    byte[] Build(QualityShiftReportDto report, TimeSpan utcOffset);
}

public interface IQualityService
{
    /// <summary>The Quality Control report for one shift.</summary>
    Task<Result<QualityShiftReportDto>> GetShiftReportAsync(
        int shiftReportId,
        CancellationToken cancellationToken = default);

    Task<QualityBoardDto> GetBoardAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes a sample of a roll still in the machine, judges it against its product's range
    /// and keeps both.
    /// </summary>
    Task<Result<QualityRunDto>> TakeSampleAsync(
        int runId,
        TakeSampleRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<QualityRangeDto>> GetRangesAsync(CancellationToken cancellationToken = default);

    Task<Result<QualityRangeDto>> SaveRangeAsync(
        int productId,
        SaveQualityRangeRequest request,
        CancellationToken cancellationToken = default);
}
