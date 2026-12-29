using Colors.Application.Common.Models;

namespace Colors.Application.Features.Inventory;

// Shapes crossing the API for the store. Specification section 6.

/// <summary>
/// One material's balance, always in its base unit. <c>IsBelowMinimum</c> is worked out
/// on the server so the screen and the reorder report can never disagree about what
/// counts as low.
/// </summary>
public sealed record MaterialStockDto(
    int MaterialId,
    string Code,
    string Name,
    string CategoryName,
    // True only for raw material. The issue screen offers these and nothing else —
    // packaging is counted from production, not carried out on a ticket.
    bool IssuedOnTickets,
    string BaseUnitName,
    string BaseUnitSymbol,
    decimal CurrentQuantity,
    decimal MinQuantity,
    bool IsBelowMinimum,
    DateTimeOffset? LastUpdated,
    // Packing issued by weight — the bags (section 19.39).
    bool WeighedWhenIssued = false,
    // What the recycler makes, held in labelled containers (section 19.48):
    // issued by scanning them, never received or counted by hand.
    bool IsRecycled = false,
    // Recycled material only (section 19.75): how much of the stock is in containers, in how
    // many, and the colour they are. What is in none is put right by the next stocktake.
    decimal? InContainers = null,
    int? Containers = null,
    int? RecycledColorId = null,
    int CategoryId = 0);

/// <summary>A line of the ledger — what moved, which way, who did it and why.</summary>
public sealed record InventoryMovementDto(
    int Id,
    int MaterialId,
    string MaterialCode,
    string MaterialName,
    string MovementTypeName,
    // +1 in, −1 out. The screen shows the sign; the quantity itself never carries one.
    int Direction,
    decimal Quantity,
    string BaseUnitSymbol,
    string UserName,
    DateTimeOffset MovementDate,
    string? Notes,
    // A delivery booked by mistake and taken back out, and the movement that did it
    // (section 19.27).
    bool IsReversed = false,
    int? ReversesMovementId = null);

/// <summary>
/// Which movements to list (section 19.78). Everything left out is not filtered on. The days
/// are the factory's, both ends included.
/// </summary>
public sealed record MovementFilter(
    int? MaterialId = null,
    MaterialScope Scope = MaterialScope.All,
    int? CategoryId = null,
    // A material's name or code.
    string? Search = null,
    int? MovementTypeId = null,
    int? UserId = null,
    DateOnly? From = null,
    DateOnly? To = null);

/// <summary>What the movements can be filtered by: only what has moved, and who moved it.</summary>
public sealed record MovementChoicesDto(
    IReadOnlyList<FilterChoiceDto> Types,
    IReadOnlyList<FilterChoiceDto> Users,
    // The year of the first movement, so the screen offers no year before it.
    int? FirstYear);

/// <summary>
/// What a material did in some days: what there was, what came in, what went out, and what
/// was left (section 19.78).
/// </summary>
public sealed record StockBalanceDto(
    decimal Opening,
    decimal In,
    decimal Out,
    decimal Closing,
    int Movements);

/// <summary>One material's balance over the days asked for.</summary>
public sealed record MaterialPeriodDto(int MaterialId, StockBalanceDto Balance);

/// <summary>One month ("2026-12") or year ("2026") of one material.</summary>
public sealed record MaterialHistoryRowDto(string Period, StockBalanceDto Balance);

/// <summary>Takes back a delivery booked in by mistake, with why (section 19.27).</summary>
public sealed record ReverseDeliveryRequest(string Reason);

/// <summary>
/// Booking a delivery in. The storekeeper picks the material, picks the unit it
/// arrived in — pallet, bag or kilogram — and types the number he counted.
/// </summary>
public sealed record ReceiveMaterialRequest(
    int MaterialId,
    // The unit as delivered. The system converts to the base unit.
    int UnitId,
    decimal Quantity,
    string? Notes);

/// <summary>
/// Correcting a balance after a stock count. Always needs a reason: a correction
/// nobody explained is a mystery a month later.
/// </summary>
public sealed record AdjustStockRequest(
    int MaterialId,
    // What the count actually found, in the base unit.
    decimal CountedQuantity,
    string Reason);

/// <summary>What one unit of a material is worth in its base unit, for the receive screen.</summary>
public sealed record ReceivingUnitDto(
    int UnitId,
    string UnitName,
    string UnitSymbol,
    decimal QuantityInBaseUnit,
    bool IsDefault);

/// <summary>
/// Which of the store's materials a person deals with (sections 19.32 and 19.37). Raw
/// material is what goes on an issue ticket; packing is everything else — the bags, the
/// wooden pallets, the consumables.
/// </summary>
public enum MaterialScope
{
    All,
    RawOnly,
    PackingOnly,
}

/// <summary>The store. Declared here, implemented in Infrastructure (section 0.1).</summary>
public interface IInventoryService
{
    /// <summary>
    /// Every material with its balance, including those never yet received, cut down to
    /// the materials the person deals with (<paramref name="scope"/>).
    /// </summary>
    Task<IReadOnlyList<MaterialStockDto>> GetStockAsync(
        bool belowMinimumOnly = false,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default);

    /// <summary>The units a material may be received in, largest first.</summary>
    Task<Result<IReadOnlyList<ReceivingUnitDto>>> GetReceivingUnitsAsync(
        int materialId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The movements, newest first, a page at a time (section 19.41). The Inventory screen
    /// also uses the filter's scope to keep to the section it shows.
    /// </summary>
    Task<Page<InventoryMovementDto>> GetMovementsAsync(
        MovementFilter filter,
        PageRequest? page = null,
        CancellationToken cancellationToken = default);

    Task<MovementChoicesDto> GetMovementChoicesAsync(
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Every active material's balance over some days (section 19.78). No start is from the
    /// beginning, no end is until now.
    /// </summary>
    Task<IReadOnlyList<MaterialPeriodDto>> GetPeriodAsync(
        DateOnly? from,
        DateOnly? to,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// One material month by month, or year by year, newest first: the ones in which it moved.
    /// </summary>
    Task<Result<IReadOnlyList<MaterialHistoryRowDto>>> GetHistoryAsync(
        int materialId,
        bool byYear = false,
        DateOnly? from = null,
        DateOnly? to = null,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Books a delivery into the store. <paramref name="scope"/> is the kind of material the
    /// person may receive; the other kind is refused (section 19.37).
    /// </summary>
    Task<Result<MaterialStockDto>> ReceiveAsync(
        ReceiveMaterialRequest request,
        int userId,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes a delivery booked by mistake back out of the store (section 19.27). The wrong
    /// delivery stays, with its reversal beside it.
    /// </summary>
    Task<Result<bool>> ReverseDeliveryAsync(
        int movementId,
        ReverseDeliveryRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Supervisor and administrator only — it overrides what the ledger says.</summary>
    Task<Result<MaterialStockDto>> AdjustAsync(
        AdjustStockRequest request,
        int userId,
        CancellationToken cancellationToken = default);
}
