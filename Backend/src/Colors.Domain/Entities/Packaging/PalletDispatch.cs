namespace Colors.Domain.Entities.Packaging;

/// <summary>
/// Some of a pallet's bags sent out, the rest left on it (specification section 19.47).
///
/// A whole pallet leaves by its own shipping date. A partial dispatch is a record of its
/// own: which pallet, who, when, and how many bags and pieces went — the counts kept as
/// they were, so the record still reads right after the pallet changes. The bags that
/// left are the pallet's bag rows that point here.
///
/// When the bags it takes are the last on the pallet, the pallet itself is shipped
/// (<see cref="EmptiedPallet"/>). Taken back, it is never deleted: who, when and why are
/// written on it, and its bags go back onto the pallet.
/// </summary>
public class PalletDispatch
{
    public int Id { get; set; }

    public int WoodenPalletId { get; set; }

    public WoodenPallet WoodenPallet { get; set; } = null!;

    public int DispatchedByUserId { get; set; }

    public DateTimeOffset DispatchedAt { get; set; }

    /// <summary>How many bags, and pieces, left in this dispatch.</summary>
    public int BagCount { get; set; }

    public int PieceCount { get; set; }

    public decimal Weight { get; set; }

    /// <summary>It took the last bags, and so shipped the pallet.</summary>
    public bool EmptiedPallet { get; set; }

    /// <summary>The goods did not go after all — who said so, when and why.</summary>
    public int? ReversedByUserId { get; set; }

    public DateTimeOffset? ReversedAt { get; set; }

    public string? ReversalReason { get; set; }

    public List<BagPalletAssignment> Bags { get; set; } = [];
}
