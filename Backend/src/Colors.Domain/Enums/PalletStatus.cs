namespace Colors.Domain.Enums;

/// <summary>
/// Where a pallet is in its life (specification section 10).
///
/// Never stored. Read off three dates and the bags actually on it — see
/// <see cref="Entities.Packaging.WoodenPallet.Status"/>.
/// </summary>
public enum PalletStatus
{
    /// <summary>Started, nothing on it. It has no colour and no product yet.</summary>
    Empty = 1,

    /// <summary>Holding bags, room for more. Its colour and product are now fixed.</summary>
    Opened = 2,

    /// <summary>Full — the product's own bags-per-pallet was reached.</summary>
    Completed = 3,

    Shipped = 4,

    /// <summary>
    /// Started by mistake and cancelled, before any bag went on it. Nothing moves in the
    /// store: its wood came on a packing ticket, and goes back on that ticket if the line
    /// does not use it (section 19.38).
    /// </summary>
    Cancelled = 5,

    /// <summary>
    /// Holding bags but not full, and closed — put away in the warehouse as it is
    /// (specification section 19.21). No more bags go on unless it is reopened; it may be
    /// dispatched like a full one.
    /// </summary>
    ClosedNotFull = 6,

    /// <summary>
    /// Finished, and some of its bags sent out on their own; the rest still on it, in
    /// stock (specification section 19.47). When the last of them go, it is Shipped.
    /// </summary>
    PartlyDispatched = 7,
    /// <summary>
    /// In the warehouse in the system but not found when it was counted (specification
    /// section 19.66). Not called shipped, so no dispatch is pretended.
    /// </summary>
    WrittenOff = 8,
}
