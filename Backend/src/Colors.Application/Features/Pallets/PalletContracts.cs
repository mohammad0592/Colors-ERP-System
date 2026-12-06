using Colors.Application.Common.Models;

namespace Colors.Application.Features.Pallets;

// Shapes crossing the API for pallets. Specification section 10.

/// <summary>
/// What the Pallets list is narrowed to (specification sections 19.40 and 19.41). Worked
/// out on the server over every pallet, not over the rows a screen has loaded, so a search
/// finds a pallet however far back it is.
/// </summary>
/// <param name="ShiftLineId">The pallets of one line of one shift.</param>
/// <param name="OpenOnly">Being built: empty, or holding bags and not yet finished.</param>
/// <param name="Status">One status only. Ignored when <paramref name="OpenOnly"/> is set.</param>
/// <param name="ProductId">The product its first bag gave it.</param>
/// <param name="ColorId">The colour its first bag gave it.</param>
/// <param name="Search">Part of the pallet's number, code, product or colour.</param>
public sealed record PalletListFilter(
    int? ShiftLineId = null,
    bool OpenOnly = false,
    Domain.Enums.PalletStatus? Status = null,
    int? ProductId = null,
    int? ColorId = null,
    string? Search = null);

public sealed record PalletSummaryDto(
    int Id,
    int PalletNumber,
    string Barcode,
    int ShiftLineId,
    string ProductionLineName,
    string ShiftName,
    DateOnly ProductionDate,
    // Both null until the first bag is scanned.
    int? ColorId,
    string? ColorName,
    int? ProductId,
    string? ProductName,
    // Worked out from two dates and the bags on it, never stored.
    string Status,
    bool IsOpen,
    // COUNT and SUM over the assignments — a pallet holds a couple of dozen at most.
    int BagCount,
    int PieceCount,
    decimal Weight,
    // From the product this pallet took off its first bag. Null while it is empty.
    int? Capacity,
    string CreatedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? ShippedAt,
    // Set while it stands closed, not full, in the warehouse (section 19.21).
    DateTimeOffset? ClosedAt);

public sealed record PalletBagDto(
    int AssignmentId,
    int ProducedBagId,
    string Barcode,
    string RollCode,
    decimal Weight,
    int PieceCount,
    string AssignedByName,
    DateTimeOffset AssignedAt,
    // A reversed row stays on the pallet's history and says who undid it and why.
    bool IsActive,
    string? ReversedByName,
    DateTimeOffset? ReversedAt,
    string? ReversalReason,
    // Sent out on its own, in a partial dispatch, and when (section 19.47). Null while it
    // is still on the pallet.
    DateTimeOffset? DispatchedAt = null);

public sealed record PalletDto(
    int Id,
    int PalletNumber,
    string Barcode,
    int ShiftLineId,
    string ProductionLineName,
    string ShiftName,
    DateOnly ProductionDate,
    int? ColorId,
    string? ColorName,
    int? ProductId,
    string? ProductName,
    string Status,
    bool IsOpen,
    int BagCount,
    int PieceCount,
    decimal Weight,
    int? Capacity,
    string CreatedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? ShippedAt,
    string? ShippedByName,
    // Set only while a pallet is back in the factory after a shipping was undone.
    DateTimeOffset? ShippingReversedAt,
    string? ShippingReversedByName,
    string? ShippingReversalReason,
    // Set only on a cancelled pallet.
    DateTimeOffset? CancelledAt,
    string? CancelledByName,
    string? CancellationReason,
    // Set only while it stands closed, not full, in the warehouse (section 19.21).
    DateTimeOffset? ClosedAt,
    string? ClosedByName,
    string? Notes,
    IReadOnlyList<PalletBagDto> Bags);

/// <summary>A bag waiting to go on a pallet.</summary>
public sealed record AvailableBagDto(
    int Id,
    string Barcode,
    string RollCode,
    int ColorId,
    string ColorName,
    int ProductId,
    string ProductName,
    decimal Weight,
    int PieceCount,
    DateTimeOffset CreatedAt);

/// <summary>
/// Starts an empty pallet. It has no colour and no product until a bag lands on it, but it
/// has its code at once — the day's number and the time it was started, on the factory's
/// clock (section 19.42) — hence the tablet's distance from UTC.
/// </summary>
public sealed record StartPalletRequest(int ShiftLineId, string? Notes, int UtcOffsetMinutes = 0);

/// <summary>
/// Puts one bag on one pallet.
///
/// The operator scans; the id is there for the office. Nothing else is given — the
/// colour and the product come from the bag itself.
///
/// <c>UtcOffsetMinutes</c> is the tablet's distance from UTC. A pallet started before
/// pallets were coded as they started is given its code the next time a bag goes on it,
/// from the time it was started (section 19.42).
/// </summary>
public sealed record ScanBagRequest(string? BagBarcode, int? ProducedBagId, int UtcOffsetMinutes = 0);

/// <summary>
/// Closes a pallet that is not full (section 19.21). One started before pallets were coded
/// as they started is given its code here if it has none yet, from the time it was started
/// (section 19.42) — hence the tablet's distance from UTC.
/// </summary>
public sealed record ClosePalletRequest(int UtcOffsetMinutes = 0);

/// <summary>
/// Undoes a wrong scan. The reason is required: a reversal without one is not a
/// correction, and the row is kept for ever either way.
/// </summary>
public sealed record ReverseAssignmentRequest(string Reason);

/// <summary>
/// Cancels a pallet started by mistake and sends its wooden pallet back to the store.
/// Only an empty one, and the reason is required for the same reason a reversal needs
/// one.
/// </summary>
public sealed record CancelPalletRequest(string Reason);

/// <summary>
/// Sends a finished pallet out of the factory.
///
/// The scan comes first, as it does everywhere else on the floor; an id is accepted for
/// the office picking off the list. Nothing else is asked for — a pallet already knows
/// what it holds, and where it went is not something this system records.
/// </summary>
public sealed record ShipPalletRequest(string? PalletBarcode, int? PalletId);

/// <summary>
/// Undoes a shipping. The reason is required, exactly as a scan reversal needs one: the
/// pallet is being put back into the factory's stock and somebody has to say why.
/// </summary>
public sealed record ReverseShipmentRequest(string Reason);

/// <summary>
/// Some of a finished pallet's bags sent out, the rest left on it (section 19.47): the
/// bags that leave, by id — each one scanned or ticked on the screen.
/// </summary>
public sealed record DispatchBagsRequest(IReadOnlyList<int> ProducedBagIds);

/// <summary>A partial dispatch taken back: the goods did not go, and why.</summary>
public sealed record ReversePalletDispatchRequest(string Reason);

/// <summary>One partial dispatch, for the list of recent ones on the Dispatch screen.</summary>
public sealed record PalletDispatchDto(
    int Id,
    int PalletId,
    string PalletBarcode,
    string? ProductName,
    string? ColorName,
    int BagCount,
    int PieceCount,
    decimal Weight,
    // It took the last bags, so the pallet shipped with it.
    bool EmptiedPallet,
    string DispatchedByName,
    DateTimeOffset DispatchedAt,
    DateTimeOffset? ReversedAt,
    string? ReversedByName,
    string? ReversalReason);

/// <summary>
/// Pallets (specification section 10).
///
/// Declared here, implemented in Infrastructure.
/// </summary>
public interface IPalletService
{
    /// <summary>The pallets, newest first, a page at a time (section 19.41).</summary>
    Task<Page<PalletSummaryDto>> GetPalletsAsync(
        PalletListFilter? filter = null,
        PageRequest? page = null,
        CancellationToken cancellationToken = default);

    Task<Result<PalletDto>> GetPalletAsync(
        int palletId,
        CancellationToken cancellationToken = default);

    /// <summary>Bags that have been made and not yet put on a pallet.</summary>
    Task<IReadOnlyList<AvailableBagDto>> GetAvailableBagsAsync(
        int? palletId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts an empty pallet and takes its wooden pallet out of the store. The store
    /// never goes below nothing, so a factory with no wood cannot start one.
    /// </summary>
    Task<Result<PalletDto>> StartPalletAsync(
        StartPalletRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Sends the wooden pallet back. Refused once a bag is on it.</summary>
    Task<Result<PalletDto>> CancelPalletAsync(
        int palletId,
        CancelPalletRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Closes a pallet that has bags but is not full, to store it in the warehouse as it
    /// is (section 19.21).
    /// </summary>
    Task<Result<PalletDto>> ClosePalletAsync(
        int palletId,
        ClosePalletRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Opens a closed pallet again, to take more bags.</summary>
    Task<Result<PalletDto>> ReopenPalletAsync(
        int palletId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The first bag sets the pallet's colour and product; every later bag must match
    /// both. Reaching the product's own bags-per-pallet completes it.
    /// </summary>
    Task<Result<PalletDto>> ScanBagAsync(
        int palletId,
        ScanBagRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Sends the bag back to the store. The assignment row stays, marked.</summary>
    Task<Result<PalletDto>> ReverseAssignmentAsync(
        int assignmentId,
        ReverseAssignmentRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Finished pallets still standing in the factory — completed, not shipped, not
    /// cancelled. This is both the dispatch list and the only answer the system has to
    /// "what finished goods are here right now".
    /// </summary>
    Task<IReadOnlyList<PalletSummaryDto>> GetPalletsInStockAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a finished pallet as gone. Refused on anything that is not completed — a
    /// half-built pallet has not left, and the database would refuse the date anyway.
    /// </summary>
    Task<Result<PalletDto>> ShipPalletAsync(
        ShipPalletRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts a pallet shipped by mistake back in the factory, with a reason. It becomes
    /// Completed again, which is what it was the moment before.
    /// </summary>
    Task<Result<PalletDto>> ReverseShipmentAsync(
        int palletId,
        ReverseShipmentRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends some of a finished pallet's bags out and leaves the rest on it, Partly
    /// dispatched (section 19.47). Sending the last of them ships the pallet.
    /// </summary>
    Task<Result<PalletDto>> DispatchBagsAsync(
        int palletId,
        DispatchBagsRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>The latest partial dispatches, newest first.</summary>
    Task<IReadOnlyList<PalletDispatchDto>> GetPartialDispatchesAsync(
        int take = 10,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes a partial dispatch back: its bags go back on their pallet, and a pallet it
    /// shipped is back in the factory.
    /// </summary>
    Task<Result<PalletDto>> ReversePartialDispatchAsync(
        int dispatchId,
        ReversePalletDispatchRequest request,
        int userId,
        CancellationToken cancellationToken = default);
}
