using Colors.Domain.Enums;

namespace Colors.Domain.Entities.Stocktaking;

/// <summary>
/// One label scanned in a stocktake (section 19.66). Scanned twice, it is still one: the
/// value is unique in its count.
/// </summary>
public class StocktakeScan
{
    public int Id { get; set; }

    public int StocktakeId { get; set; }

    public Stocktake Stocktake { get; set; } = null!;

    /// <summary>What was scanned or typed, cleaned as every lookup cleans it.</summary>
    public required string Value { get; set; }

    /// <summary>What the label names. Null for a label the system does not know.</summary>
    public BarcodeObjectType? ObjectType { get; set; }

    public int? ObjectId { get; set; }

    /// <summary>
    /// A pallet whose bags are being counted one by one (the recount): when applied, the bags
    /// scanned into it are what is on it.
    /// </summary>
    public bool IsRecount { get; set; }

    /// <summary>A bag scanned as part of a pallet's recount: the pallet it was found on.</summary>
    public int? RecountOfPalletId { get; set; }

    /// <summary>
    /// What a container of recycled material weighed when it was counted, in kilograms. Null
    /// when it was only scanned: it is there, with the weight the system has for it.
    /// </summary>
    public decimal? CountedWeight { get; set; }

    public int ScannedByUserId { get; set; }

    public DateTimeOffset ScannedAt { get; set; }
}
