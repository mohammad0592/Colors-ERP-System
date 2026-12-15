using Colors.Domain.Common;
using Colors.Domain.Enums;

namespace Colors.Domain.Entities.MasterData;

/// <summary>
/// A physical material the factory buys and consumes. Identified by its code, never
/// by its name (specification section 4).
/// </summary>
public class Material : MasterEntity
{
    /// <summary>Unique, e.g. MAT0001. The stable identity; names may be rewritten.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// The material's name in Arabic, as the factory's own lists write it — "بودرة التالك".
    /// <see cref="MasterEntity.Name"/> is the English one. Kept and edited in Master Data;
    /// every other screen shows the English name.
    /// </summary>
    public string? ArabicName { get; set; }

    public int CategoryId { get; set; }

    public MaterialCategory Category { get; set; } = null!;

    /// <summary>
    /// The unit stock is held in — usually kg. Every quantity for this material is
    /// stored in this unit only; packagings convert on the way in.
    /// </summary>
    public int BaseUnitId { get; set; }

    public Unit BaseUnit { get; set; } = null!;

    /// <summary>Below this, the stock report shows the material as low.</summary>
    public decimal MinQuantity { get; set; }

    /// <summary>
    /// Weight of one piece in the base unit, when known — a large bag is 0.085 kg.
    /// Lets the system cross-check weighed packaging against counted packaging
    /// (specification section 10).
    /// </summary>
    public decimal? UnitWeight { get; set; }

    /// <summary>
    /// Which packaging material the system counts this row as, if any
    /// (specification section 10).
    ///
    /// Three of them do not need typing: what the shift produced already says how many
    /// were used. Left empty, the material is typed by hand like tape and shrink — so
    /// the list is not a fixed set of six, it is however many the factory keeps.
    /// </summary>
    public CountedPackaging CountedAs { get; set; }

    /// <summary>
    /// True for what the recycler makes (specification section 11), held in labelled
    /// containers: white, black, and one more for every other colour (section 19.72).
    ///
    /// A flag rather than a search for a material named "Recycled Material": renaming that
    /// row would send a shift's output nowhere, with no error to notice.
    /// </summary>
    public bool IsRecycledOutput { get; set; }

    /// <summary>
    /// The one colour of container this recycled material is, or empty for the one that takes
    /// every colour without a material of its own. One material a colour and one for the rest
    /// — unique indexes see to that — so a container always has exactly one pile to go into.
    /// </summary>
    public int? RecycledColorId { get; set; }
    public Color? RecycledColor { get; set; }

    /// <summary>
    /// Packing issued by its weight (specification section 19.39) — the bags. Its weight is
    /// required on a packing ticket and its count is optional; any other packing is the
    /// other way round. Kept in kilograms for the same reason: the required figure is the
    /// one the store moves by, so a weighed material's stock is a weight.
    /// </summary>
    public bool WeighedWhenIssued { get; set; }

    /// <summary>Reserved for a future version; v1 barcodes rolls, bags and pallets only.</summary>
    public bool BarcodeTracked { get; set; }

    public string? Notes { get; set; }

    public List<MaterialPackaging> Packagings { get; set; } = [];
}
