using Colors.Domain.Enums;

namespace Colors.Domain.Entities.Stocktaking;

/// <summary>
/// One thing an applied stocktake changed (section 19.66): a roll written off, a pallet
/// back in stock, a bag taken off a pallet. Kept as words as well as ids, so the record
/// reads the same however the roll, bag or pallet changes afterwards.
/// </summary>
public class StocktakeChange
{
    public int Id { get; set; }

    public int StocktakeId { get; set; }

    public Stocktake Stocktake { get; set; } = null!;

    public StocktakeChangeKind Kind { get; set; }

    /// <summary>
    /// Null for recycled stock that was in no container (section 19.75): that is a material's
    /// figure in the store, not a thing with a label, and <see cref="ObjectId"/> names the material.
    /// </summary>
    public BarcodeObjectType? ObjectType { get; set; }

    public int ObjectId { get; set; }

    /// <summary>Its code — the roll code, or the bag's or pallet's label.</summary>
    public required string Code { get; set; }

    /// <summary>What it is: "Normal · White", "Big Plate · Black · 20 bags".</summary>
    public required string Description { get; set; }

    /// <summary>What the system said, and what it says now.</summary>
    public required string Was { get; set; }

    public required string Now { get; set; }
}
