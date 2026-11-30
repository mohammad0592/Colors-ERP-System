using Colors.Application.Common.Models;

namespace Colors.Application.Features.Packaging;

// Shapes crossing the API for packaging. Specification sections 10 and 19.38.

/// <summary>
/// One packing material a line was given in a shift, over all its packing tickets: how
/// much went out, how much came back, and so how much was used.
/// </summary>
public sealed record PackingIssuedMaterialDto(
    int MaterialId,
    string MaterialCode,
    string MaterialName,
    string UnitSymbol,
    decimal Issued,
    decimal Returned,
    // Issued less returned. Calculated, never stored.
    decimal Used,
    // The count and the weight, out, back and used (section 19.39). Null where none of
    // its tickets gave that figure.
    decimal? IssuedCount = null,
    decimal? ReturnedCount = null,
    decimal? UsedCount = null,
    decimal? IssuedWeight = null,
    decimal? ReturnedWeight = null,
    decimal? UsedWeight = null);

/// <summary>One packing ticket behind those figures.</summary>
public sealed record PackingTicketDto(
    int Id,
    int TicketNumber,
    string Status,
    string IssuedByName,
    DateTimeOffset CreatedAt);

/// <summary>
/// The packing one line of a shift was given by Inventory Manager - P (section 19.38).
/// Read only: the store issues it and takes the leftover back; the line only sees it.
/// </summary>
public sealed record PackingIssuedDto(
    int ShiftLineId,
    string ProductionLineName,
    string ShiftName,
    DateOnly ProductionDate,
    IReadOnlyList<PackingIssuedMaterialDto> Materials,
    IReadOnlyList<PackingTicketDto> Tickets);

/// <summary>
/// The packing given to the lines (specification section 19.38).
///
/// Declared here, implemented in Infrastructure.
/// </summary>
public interface IPackagingService
{
    /// <summary>
    /// The shift that is running: each of its lines that packs, with the packing it has been
    /// given so far. Empty when no shift is open.
    /// </summary>
    Task<IReadOnlyList<PackingIssuedDto>> GetCurrentAsync(CancellationToken cancellationToken = default);

    /// <summary>The packing one line of a shift was given.</summary>
    Task<Result<PackingIssuedDto>> GetForLineAsync(
        int shiftLineId,
        CancellationToken cancellationToken = default);
}
