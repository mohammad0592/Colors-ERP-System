namespace Colors.Domain.Enums;

/// <summary>Where a stocktake is (specification section 19.66).</summary>
public enum StocktakeStatus
{
    /// <summary>Open: the warehouse is being scanned. Nothing in stock has changed.</summary>
    Counting = 1,

    /// <summary>Its differences were reviewed and applied. Read only from then on.</summary>
    Applied = 2,

    /// <summary>Given up before it was applied. Nothing changed.</summary>
    Cancelled = 3,
}
