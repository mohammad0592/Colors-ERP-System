namespace Colors.Domain.Entities.Stocktaking;

/// <summary>Where a roll was at one moment, as its records tell it afterwards.</summary>
public enum RollWas
{
    InStock = 1,

    /// <summary>In stock, but taken out of the thermo unfinished: less of it than it weighed (section 19.23).</summary>
    PartUsed = 2,

    InThermo = 3,
    Formed = 4,
    WrittenOff = 5,
    Scrapped = 6,
    Cancelled = 7,
}

/// <summary>What a stocktake said about one roll (section 19.84).</summary>
public enum StocktakeRollResult
{
    /// <summary>In stock, and found in the warehouse.</summary>
    Counted = 1,

    /// <summary>Gone in the system, but found in the warehouse: back in stock.</summary>
    PutBack = 2,

    /// <summary>In stock, not scanned, and left as it was by whoever applied the count.</summary>
    NotCounted = 3,

    /// <summary>In stock, not found: written off.</summary>
    TakenOut = 4,

    /// <summary>Scanned, but not in stock before or after: in the thermo, scrapped, or left as it was.</summary>
    NotInStock = 5,
}

/// <summary>Something that moved a roll, and where it was from then on.</summary>
/// <param name="At">When.</param>
/// <param name="Then">Where that left it.</param>
/// <param name="StocktakeId">The stocktake that did it, when one did.</param>
public sealed record RollEvent(DateTimeOffset At, RollWas Then, int? StocktakeId = null);

/// <summary>
/// Which rolls were in stock when a stocktake was applied (specification section 19.84).
///
/// A stocktake keeps what it scanned and what it changed. Neither says what stayed: a roll
/// somebody left unticked in the review is still in stock with no line about it, and one
/// scanned may have been in the thermo or scrapped all along. A roll's status does not say
/// either, because it is today's. So where each roll was that day is worked out from what has
/// happened to it, which also answers for stocktakes applied before there was this report.
/// </summary>
public static class RollsAtStocktake
{
    /// <summary>Where the roll was just before the stocktake was applied, and just after.</summary>
    public static (RollWas Before, RollWas After) At(
        IEnumerable<RollEvent> events,
        int stocktakeId,
        DateTimeOffset appliedAt)
    {
        var before = RollWas.InStock;
        var after = RollWas.InStock;

        // At the same moment the stocktake comes last: it found the roll as it already was.
        foreach (var one in events
                     .Where(e => e.At <= appliedAt)
                     .OrderBy(e => e.At)
                     .ThenBy(e => e.StocktakeId is not null))
        {
            after = one.Then;
            if (one.StocktakeId != stocktakeId)
            {
                before = one.Then;
            }
        }

        return (before, after);
    }

    /// <summary>Null for a roll the stocktake had nothing to do with.</summary>
    public static StocktakeRollResult? Result(RollWas before, RollWas after, bool scanned) =>
        (IsInStock(before), IsInStock(after)) switch
        {
            (true, true) => scanned ? StocktakeRollResult.Counted : StocktakeRollResult.NotCounted,
            (true, false) => StocktakeRollResult.TakenOut,
            (false, true) => StocktakeRollResult.PutBack,
            _ => scanned ? StocktakeRollResult.NotInStock : null,
        };

    private static bool IsInStock(RollWas was) => was is RollWas.InStock or RollWas.PartUsed;
}
