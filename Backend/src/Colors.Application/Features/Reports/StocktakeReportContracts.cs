using System.Text.Json.Serialization;
using Colors.Application.Common.Models;

namespace Colors.Application.Features.Reports;

// What a stocktake did to the rolls: the ones it took out of the inventory, the ones that
// stayed, and their weight (specification section 19.84).

/// <summary>The tables of the report. Each is a list of its own.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StocktakeReportPart>))]
public enum StocktakeReportPart
{
    TakenOut = 1,
    Stayed = 2,
    NotInStock = 3,
}

/// <summary>What to show of it. Null means everything. The type is the recipe, as in the monthly report.</summary>
public sealed record StocktakeReportFilter(
    StocktakeReportPart? Part = null,
    int? ColorId = null,
    int? TypeId = null);

public sealed record StocktakeReportRollDto(
    string RollCode,
    string? GeneralCode,
    int RecipeNumber,
    string TypeName,
    string ColorName,
    // The shift that made it.
    DateOnly ProductionDate,
    string ShiftName,
    decimal? Weight,
    decimal? Length,
    decimal? PlateWeight,
    decimal? AverageThickness,
    decimal? AbsorbencyPercentage,
    // "Counted", "PutBack", "NotCounted", "TakenOut", "NotInStock"
    string Result,
    // Where the system had it just before: "InStock", "PartUsed", "Formed"...
    string Was,
    // Null for one that was not scanned.
    string? CountedByName,
    DateTimeOffset? CountedAt,
    // Today's status, which is not the day's: a roll that stayed may have been formed since.
    string StatusNow,
    string? Notes);

/// <summary>Some rolls added up.</summary>
public sealed record StocktakeReportAmountDto(
    int Rolls,
    decimal Weight,
    decimal Length,
    // Counted, but with no weight yet, so the weight is short of theirs.
    int Unweighed);

public sealed record StocktakeReportSectionDto(
    StocktakeReportPart Part,
    IReadOnlyList<StocktakeReportRollDto> Rolls,
    StocktakeReportAmountDto Total);

/// <summary>One kind of roll — its general code, type and colour — through the stocktake.</summary>
public sealed record StocktakeReportKindDto(
    string? Code,
    string TypeName,
    string ColorName,
    StocktakeReportAmountDto Before,
    StocktakeReportAmountDto TakenOut,
    StocktakeReportAmountDto PutBack,
    StocktakeReportAmountDto Stayed);

public sealed record StocktakeReportDto(
    int StocktakeId,
    int Number,
    string OpenedByName,
    DateTimeOffset OpenedAt,
    string AppliedByName,
    DateTimeOffset AppliedAt,
    StocktakeReportFilter Filter,
    // Before, less what was taken out, plus what was put back, is what stayed.
    StocktakeReportAmountDto Before,
    StocktakeReportAmountDto TakenOut,
    StocktakeReportAmountDto PutBack,
    StocktakeReportAmountDto Stayed,
    // Of those that stayed, the ones nobody scanned.
    int NotCounted,
    IReadOnlyList<StocktakeReportSectionDto> Sections,
    IReadOnlyList<StocktakeReportKindDto> Kinds,
    // Everything there is to choose from, whatever is chosen now.
    IReadOnlyList<MonthlyReportOptionDto> Colours,
    IReadOnlyList<MonthlyReportOptionDto> Types);

public interface IStocktakeReportService
{
    /// <summary>The report of one applied stocktake that counted rolls.</summary>
    Task<Result<StocktakeReportDto>> GetAsync(
        int stocktakeId,
        StocktakeReportFilter filter,
        CancellationToken cancellationToken = default);
}

/// <summary>The report as an Excel file, with the same filters applied.</summary>
public interface IStocktakeReportExcel
{
    /// <param name="report">The report, already filtered.</param>
    /// <param name="utcOffset">The browser's, so the times read as the factory's clock.</param>
    byte[] Build(StocktakeReportDto report, TimeSpan utcOffset);
}
