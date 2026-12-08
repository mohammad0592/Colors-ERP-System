using Colors.Domain.Entities.Production;

namespace Colors.Domain.Entities.Packaging;

/// <summary>
/// One bag put on one pallet (specification section 10).
///
/// The most repeated manual action in the factory, so who did it is recorded on every
/// row. Without a barcode on each bag none of this is possible: the real form shows
/// pallets of 15 built from rolls of 12, 9 and 14, so a pallet holds bags from more than
/// one roll and nothing else could say which roll a bag came from.
///
/// <b>Rows are never deleted.</b> A wrong scan is undone by filling in the three
/// reversal columns, which sends the bag back to <c>Available</c> and leaves both events
/// in the history.
/// </summary>
public class BagPalletAssignment
{
    public int Id { get; set; }

    public int ProducedBagId { get; set; }

    public ProducedBag ProducedBag { get; set; } = null!;

    public int WoodenPalletId { get; set; }

    public WoodenPallet WoodenPallet { get; set; } = null!;

    public int AssignedByUserId { get; set; }

    public DateTimeOffset AssignedAt { get; set; }

    /// <summary>
    /// The thermo line of the shift the bag was put on the pallet in (section 19.51). A
    /// pallet still being built when its shift ends goes on filling on the next, so each
    /// shift's report shows the bags put on it then — not every bag the pallet ever held.
    /// </summary>
    public int ShiftLineId { get; set; }

    // ---- the undo, when a bag went on the wrong pallet ---------------------
    // All three move together: a reversal without a reason is not a correction, it is
    // a second mistake.

    public int? ReversedByUserId { get; set; }

    public DateTimeOffset? ReversedAt { get; set; }

    public string? ReversalReason { get; set; }

    /// <summary>
    /// The partial dispatch that took this bag off the pallet and out of the factory
    /// (section 19.47). Null while the bag is still on the pallet — or went with the
    /// whole pallet. Cleared again if that dispatch is taken back.
    /// </summary>
    public int? PalletDispatchId { get; set; }

    public PalletDispatch? PalletDispatch { get; set; }

    /// <summary>True while this row still puts the bag on the pallet.</summary>
    public bool IsActive => ReversedAt is null;

    /// <summary>Still standing on the pallet: put on, not taken off, not dispatched.</summary>
    public bool IsOnPallet => ReversedAt is null && PalletDispatchId is null;
}
