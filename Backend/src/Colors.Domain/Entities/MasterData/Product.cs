using Colors.Domain.Common;
using Colors.Domain.Entities.Recipes;

namespace Colors.Domain.Entities.MasterData;

/// <summary>
/// Something the factory makes (specification section 4) — Normal Big Plate, 3-Compartment
/// Lunch Box, Small Burger Box.
///
/// There is no separate list of moulds. The mould is what shapes the product, so naming
/// the product says which mould it came off, and keeping both lists meant writing every
/// shape down twice. The product is chosen once, on the roll at the extruder
/// (section 19.1), and the bags formed from that roll are that product.
///
/// Size lives in the name — "Big Plate", "Small Burger Box" — rather than in a separate
/// list, because not every product has a size.
/// </summary>
public class Product : MasterEntity
{
    /// <summary>
    /// The name in Arabic, printed on the bag's label under the English one
    /// (specification section 19.33). The floor reads Arabic; the code and the English
    /// name stay because the customers and the reports use them. Optional: a product
    /// without one prints the English name alone.
    /// </summary>
    public string? ArabicName { get; set; }

    /// <summary>Plate · Lunch Box · Burger Box. For grouping in reports.</summary>
    public int ProductTypeId { get; set; }

    public ProductType ProductType { get; set; } = null!;

    /// <summary>
    /// Which main recipe its rolls are made to — Normal plates from Normal, the lunch
    /// and burger boxes from Lunch Box (specification section 5). A roll declared for
    /// this product must be made to this recipe, so the roll screen only offers the
    /// products the chosen recipe can make.
    ///
    /// Empty only on products made before this existed and not yet given one. The
    /// seeder fills those in on startup, and Master Data will not save a product
    /// without it.
    /// </summary>
    public int? RecipeFamilyId { get; set; }

    public RecipeFamily? RecipeFamily { get; set; }

    /// <summary>
    /// The NOR/ABS distinction, decided by what was mixed into the roll. A flag, never
    /// matched on the name.
    ///
    /// Copied from the recipe family when the product is saved, never typed in, so the
    /// two cannot disagree. Kept on the product because the code printed on every bag
    /// reads it.
    /// </summary>
    public bool IsAbsorbent { get; set; }

    /// <summary>
    /// Pieces in one packed bag — 500 for a plate, 250 for a meal box or clamshell.
    /// The multiplier behind <c>PieceCount = BagCount × PiecesPerBag</c>, read from
    /// here so it is never written into the code.
    /// </summary>
    public int PiecesPerBag { get; set; }

    /// <summary>
    /// Small bags consumed making one packed bag. Two for plates, whose big bag holds
    /// two small ones inside; one for a meal box or clamshell, packed in the small bag
    /// directly.
    /// </summary>
    public int SmallBagsPerBag { get; set; } = 1;

    /// <summary>
    /// Large bags consumed making one packed bag — one for a plate, none for a meal box
    /// or clamshell, which go in the small bag directly (specification section 10).
    ///
    /// Its own column rather than a reading of <see cref="SmallBagsPerBag"/>. Two smalls
    /// does mean a big bag holding them today, but that is a guess about why a number is
    /// what it is: a product needing two large bags, or one small inside a large, would
    /// break it silently. Two columns state the two facts.
    /// </summary>
    public int LargeBagsPerBag { get; set; }

    /// <summary>Bags that complete a pallet — 15 for plates, about 21 for the rest.</summary>
    public int BagsPerPallet { get; set; }

    /// <summary>
    /// The thickness a roll made for this product should come out at, in millimetres
    /// (specification section 19.1). Either end may be missing — "more than 3 mm" has no
    /// top — and both may be, which means nobody has measured the range yet.
    ///
    /// <b>A verdict, never a gate.</b> The first rolls of a run come out at the wrong
    /// thickness while the machine is still being set, and they are still rolls for this
    /// product. Refusing them would refuse exactly the rolls a man is standing over trying
    /// to fix. So the range is compared, the answer is written down, and nothing stops.
    /// </summary>
    public decimal? MinThickness { get; set; }

    public decimal? MaxThickness { get; set; }

    /// <summary>
    /// What one piece of this product should weigh, in grams, for a quality sample to pass
    /// (specification section 19.46). Both or neither: a product without a range cannot
    /// have its samples judged, and Quality Control is told to have it set first.
    /// </summary>
    public decimal? MinPieceWeight { get; set; }

    public decimal? MaxPieceWeight { get; set; }

    /// <summary>
    /// Whether a roll measured at this average thickness is what this product asks for.
    /// Null when there is no range to judge it against — which is not the same as
    /// failing, and must not be shown as if it were.
    ///
    /// Inclusive at both ends: a roll at exactly 3.0 mm for a product of 2.8–3.0 is in.
    /// </summary>
    public bool? ThicknessInSpec(decimal averageThickness)
    {
        if (MinThickness is null && MaxThickness is null)
        {
            return null;
        }

        return (MinThickness is null || averageThickness >= MinThickness)
            && (MaxThickness is null || averageThickness <= MaxThickness);
    }
}
