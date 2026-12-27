namespace Colors.Domain.Enums;

/// <summary>What a stocktake found about one roll, bag, pallet or container (sections 19.66 and 19.75).</summary>
public enum StocktakeChangeKind
{
    /// <summary>In stock in the system, not found in the warehouse: written off.</summary>
    Missing = 1,

    /// <summary>Found in the warehouse though the system said it had gone: back in stock.</summary>
    Found = 2,

    /// <summary>Found somewhere else than the system said: off a pallet, or onto another.</summary>
    Moved = 3,

    /// <summary>A container of recycled material weighed something else than the system said.</summary>
    Weighed = 4,
}
