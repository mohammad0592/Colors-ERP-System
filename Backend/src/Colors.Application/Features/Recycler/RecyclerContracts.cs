using Colors.Application.Common.Models;

namespace Colors.Application.Features.Recycler;

// Shapes crossing the API for the recycler and its containers. Specification sections 11
// and 19.48.

/// <summary>
/// One container of recycled material. Records from before containers have no code and
/// no colour, and nothing is left in them; they stay as what those shifts produced.
/// </summary>
public sealed record RecycledContainerDto(
    int Id,
    // Its code, which is also its barcode. Null on a record from before containers.
    string? Barcode,
    int? ColorId,
    string? ColorName,
    // What was put in it, and what is still in it.
    decimal Weight,
    decimal RemainingWeight,
    bool IsEmpty,
    // Filled by the recycler, or left over from an issue ticket.
    bool IsLeftover,
    int? ShiftLineId,
    string ProductionLineName,
    string ShiftName,
    DateOnly ProductionDate,
    // A leftover's ticket.
    int? TicketNumber,
    string RecordedByName,
    DateTimeOffset RecordedAt,
    string? Notes,
    string? EditedByName,
    DateTimeOffset? EditedAt,
    // The material its weight is stocked as: white, black, or the general one (19.72).
    int? MaterialId = null,
    string? MaterialName = null,
    // Given its label at a stocktake, having had none (section 19.75): the stocktake's
    // number. The line and shift above then name the stocktake, and the date its day.
    int? StocktakeNumber = null,
    // What stocktakes have added to it, or taken off.
    decimal StocktakeChange = 0m,
    // Nothing of it is in the store because it is somewhere else (section 19.82): out on this
    // ticket, still to be weighed back in, or under this new code, given to what was left.
    int? OutOnTicket = null,
    string? RelabelledAs = null,
    // A leftover's container before: the code it went out under.
    string? CameFrom = null);

/// <summary>A material the recycler fills: one colour's own, or the one for the rest (section 19.72).</summary>
public sealed record RecycledPileDto(int? ColorId, string Name);

/// <summary>
/// The recycler's form for one line of a shift: the containers it has filled so far, so
/// the operator sees what is already in and can correct or reprint any of them.
/// </summary>
public sealed record RecyclerDraftDto(
    int ShiftLineId,
    string ProductionLineName,
    string ShiftName,
    DateOnly ProductionDate,
    // The materials the containers are added to, by colour, so the screen can name the one
    // the chosen colour goes into. The one with no colour takes every other.
    IReadOnlyList<RecycledPileDto> Piles,
    // False once the shift has finished: its containers can still be corrected, but no
    // more are added to it.
    bool TakesContainers,
    IReadOnlyList<RecycledContainerDto> Containers);

/// <summary>
/// A container the recycler has just filled: its colour and weight, in kilograms, more
/// than nothing. The tablet's time zone names the container by the factory's clock.
/// </summary>
public sealed record AddRecycledContainerRequest(
    int ShiftLineId,
    int ColorId,
    decimal Weight,
    string? Notes,
    int UtcOffsetMinutes = 0);

/// <summary>
/// A container's weight or colour corrected. Its weight cannot go below what has already
/// been issued out of it.
/// </summary>
public sealed record UpdateRecycledContainerRequest(int ColorId, decimal Weight, string? Notes);

/// <summary>
/// One page of the recycler's containers (section 19.41), with what every container the
/// list holds weighed altogether — so the total under the table is the whole list's, not
/// the part that has been scrolled to.
/// </summary>
public sealed record RecyclerPageDto(
    IReadOnlyList<RecycledContainerDto> Items,
    string? Next,
    int Total,
    decimal TotalWeight);

/// <summary>Recycled material of one colour still in the store, and in how many containers.</summary>
public sealed record RecycledColourStockDto(
    int ColorId,
    string ColorName,
    decimal Weight,
    int Containers,
    // The material it is stocked as (section 19.72).
    string? MaterialName = null);

/// <summary>The recycled material in the store, colour by colour (section 19.48).</summary>
public sealed record RecycledStockDto(
    decimal Total,
    IReadOnlyList<RecycledColourStockDto> ByColour);

/// <summary>Which containers to list on the store's Recycled material tab.</summary>
public sealed record RecycledContainerFilter(
    bool InStoreOnly = true,
    int? ColorId = null,
    string? Search = null,
    // The days it was filled, or weighed back in, both ends included (section 19.78).
    DateOnly? From = null,
    DateOnly? To = null);

/// <summary>
/// The recycler and its containers (specification sections 11 and 19.48).
///
/// Declared here, implemented in Infrastructure.
/// </summary>
public interface IRecyclerService
{
    /// <summary>The containers the recycler filled, newest first, a page at a time (section 19.41).</summary>
    Task<RecyclerPageDto> GetAllAsync(
        int? shiftReportId = null,
        PageRequest? page = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Every container, leftovers too, newest first — the store's view, by colour or code.
    /// </summary>
    Task<RecyclerPageDto> GetContainersAsync(
        RecycledContainerFilter filter,
        PageRequest? page = null,
        CancellationToken cancellationToken = default);

    /// <summary>The recycled material in the store, colour by colour.</summary>
    Task<RecycledStockDto> GetStockAsync(CancellationToken cancellationToken = default);

    /// <summary>A container by its id — a draft ticket names its containers so (section 19.53).</summary>
    Task<Result<RecycledContainerDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>A container by the code on its label — what a scan at the store asks.</summary>
    Task<Result<RecycledContainerDto>> GetByCodeAsync(
        string code,
        CancellationToken cancellationToken = default);

    Task<Result<RecyclerDraftDto>> GetDraftAsync(
        int shiftLineId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a container, gives it its code, and posts one <c>Production</c> movement
    /// that adds its weight to the store — all three, or none.
    /// </summary>
    Task<Result<RecycledContainerDto>> AddAsync(
        AddRecycledContainerRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Corrects a container's colour or weight. A change of weight moves the store by the
    /// difference, as an adjustment.
    /// </summary>
    Task<Result<RecycledContainerDto>> UpdateAsync(
        int id,
        UpdateRecycledContainerRequest request,
        int userId,
        CancellationToken cancellationToken = default);
}
