using System.Text.Json.Serialization;
using Colors.Application.Common.Models;

namespace Colors.Application.Features.Reports;

// What the factory made in a month, by general code and weight (specification section
// 19.69): rolls by the code of their kind, bags by their product code, pallets by P and the
// code of the bags on them.

/// <summary>What the monthly report counts. Each is a table of its own.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MonthlyKind>))]
public enum MonthlyKind
{
    Roll = 1,
    Bag = 2,
    Pallet = 3,
}

/// <summary>
/// What to show of the month. Null means everything. The type is the recipe — Normal, Lunch
/// Box, Absorbent — and for a bag or a pallet it is the recipe of the rolls it came from.
/// </summary>
public sealed record MonthlyReportFilter(
    MonthlyKind? Kind = null,
    int? ColorId = null,
    int? TypeId = null);

/// <summary>One general code, and everything made under it in the month.</summary>
public sealed record MonthlyReportRowDto(
    // Null for a kind of roll the factory's list has no code for (section 19.55).
    string? Code,
    // The product. Null for a roll, whose type and colour say what it is.
    string? ProductName,
    string TypeName,
    // More than one where a code covers several: the burger boxes are BB in any colour.
    string ColorName,
    int Count,
    decimal Weight,
    // Rolls only: made but not weighed yet, so counted with no weight.
    int Unweighed,
    // Bags only: the plates in them, each bag with the number it was packed with — 250 in
    // one product, 500 in another.
    int? Plates = null);

/// <summary>
/// The rolls, the bags or the pallets. Never added to one another: the bags are made of the
/// rolls and the pallets of the bags, so one total would count the same plastic three times.
/// </summary>
public sealed record MonthlyReportSectionDto(
    MonthlyKind Kind,
    IReadOnlyList<MonthlyReportRowDto> Rows,
    int TotalCount,
    decimal TotalWeight,
    int TotalUnweighed,
    int? TotalPlates = null);

/// <summary>A colour or a type that can be chosen.</summary>
public sealed record MonthlyReportOptionDto(int Id, string Name);

public sealed record MonthlyReportDto(
    // The first day of the month.
    DateOnly Month,
    MonthlyReportFilter Filter,
    IReadOnlyList<MonthlyReportSectionDto> Sections,
    // Everything there is to choose from, whatever is chosen now.
    IReadOnlyList<MonthlyReportOptionDto> Colours,
    IReadOnlyList<MonthlyReportOptionDto> Types);

public interface IMonthlyReportService
{
    /// <param name="month">"2026-12".</param>
    /// <param name="filter">What to show of it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<Result<MonthlyReportDto>> GetAsync(
        string month,
        MonthlyReportFilter filter,
        CancellationToken cancellationToken = default);
}

/// <summary>The report as an Excel file, with the same filters applied.</summary>
public interface IMonthlyReportExcel
{
    byte[] Build(MonthlyReportDto report);
}
