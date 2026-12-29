using Colors.Domain.Enums;

namespace Colors.Domain.Entities.Stocktaking;

/// <summary>
/// A count of the rolls, bags and pallets in the warehouse (specification section 19.66),
/// and of the containers of recycled material (section 19.75).
///
/// The system had drifted from the floor while it was being tried out: pallets sent out
/// with nobody dispatching them, bags never put on a pallet, rolls formed without being
/// put into the thermo. A stocktake puts it right in three steps — the warehouse is
/// scanned, the differences are reviewed, and they are applied at once — so a corner
/// nobody counted can be left out before anything is written off.
///
/// Counted between shifts: one cannot start while a shift is open, and no shift opens
/// while one is counting, so what the system expects stands still under the count.
/// </summary>
public class Stocktake
{
    public int Id { get; set; }

    /// <summary>Stocktake 1, 2, 3 — what the written-off labels name.</summary>
    public int Number { get; set; }

    public StocktakeStatus Status { get; set; } = StocktakeStatus.Counting;

    /// <summary>
    /// What this one counts, chosen when it is opened (section 19.76). What is not chosen
    /// cannot be scanned into it, and its stock is never touched: not scanned would
    /// otherwise read as not there, and all of it would be written off.
    /// </summary>
    public bool CountsRolls { get; set; } = true;

    /// <summary>Bags and pallets are one choice: a pallet scanned brings the bags on it.</summary>
    public bool CountsBagsAndPallets { get; set; } = true;

    /// <summary>The containers of recycled material, and the recycled stock in Inventory.</summary>
    public bool CountsRecycle { get; set; } = true;

    public int OpenedByUserId { get; set; }

    public DateTimeOffset OpenedAt { get; set; }

    public int? AppliedByUserId { get; set; }

    public DateTimeOffset? AppliedAt { get; set; }

    public int? CancelledByUserId { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public List<StocktakeScan> Scans { get; set; } = [];

    /// <summary>What applying it changed, kept so the count can be looked back on.</summary>
    public List<StocktakeChange> Changes { get; set; } = [];
}
