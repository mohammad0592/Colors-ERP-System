using Colors.Application.Common.Models;

namespace Colors.Application.Features.Reports;

// What a shift has made so far, as the dashboard shows it. It was a report of its own until
// section 19.68; the figures are still worked out the same way. Specification section 13.

/// <summary>
/// One product made during the shift, in the shape of the paper form's summary block.
/// </summary>
public sealed record ShiftProductLineDto(
    int ProductId,
    string ProductName,
    int RollsUsed,
    decimal RollWeightUsed,
    int BagCount,
    int PieceCount,
    // Pieces × each roll's own measured plate weight, never one shared figure.
    decimal ProductWeight,
    // Roll weight less product weight — what the forming threw away.
    decimal LossWeight,
    // Loss as a share of the roll weight. Null where no roll was weighed.
    decimal? LossPercentage);

public sealed record ShiftSummaryReportDto(
    int ShiftReportId,
    DateOnly ProductionDate,
    string ShiftName,
    string Status,
    string? SupervisorName,
    decimal? ElectricityUsed,
    // The extruder's side of the shift.
    int RollsProduced,
    decimal RollWeightProduced,
    // The thermo's side, then the same again per product.
    int RollsFormed,
    decimal RollWeightUsed,
    int BagCount,
    int PieceCount,
    decimal ProductWeight,
    decimal LossWeight,
    decimal? LossPercentage,
    // The packing and recycling sides.
    int PalletsBuilt,
    int PalletsCompleted,
    decimal RecycledMaterialProduced,
    IReadOnlyList<ShiftProductLineDto> Products);

/// <summary>
/// The running shift's figures (specification section 13). A <b>read</b> over records that
/// already exist: nothing here stores a figure, so it cannot drift from the data underneath.
///
/// Declared here, implemented in Infrastructure.
/// </summary>
public interface IReportsService
{
    /// <summary>The paper form's summary block, worked out rather than typed.</summary>
    Task<Result<ShiftSummaryReportDto>> GetShiftSummaryAsync(
        int shiftReportId,
        CancellationToken cancellationToken = default);
}
