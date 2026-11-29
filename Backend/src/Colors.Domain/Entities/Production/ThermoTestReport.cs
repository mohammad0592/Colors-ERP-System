using Colors.Domain.Entities.MasterData;

namespace Colors.Domain.Entities.Production;

/// <summary>
/// What was measured after the roll was formed (specification section 9).
///
/// Written by the Thermo Operator, from the factory's own form. Separate from the run for
/// the same reason the roll's test is separate from the roll: a different moment.
///
/// <b>Entering bags creates them.</b> The bags come off the machine while the roll is
/// still forming, so they are entered as they are packed: as many times as the men like
/// while the roll runs, each entry adding to <see cref="BagCount"/>, and once more after it
/// comes out, which closes the count (specification section 19.35). The first entry
/// writes this record, with the weights; the later ones only add bags.
///
/// <b>No duplication.</b> Roll weight, length and thickness are on the paper form but
/// are not here: they already exist in <see cref="RollTestReport"/>. The screen shows
/// them read-only, in the position the operator is used to.
/// </summary>
public class ThermoTestReport
{
    public int Id { get; set; }

    public int ThermoProductionId { get; set; }

    public ThermoProduction ThermoProduction { get; set; } = null!;

    /// <summary>
    /// حجم الصنف — what was made. Never chosen here: it is the product the roll was made
    /// for. Stored rather than read through the roll, so the count keeps saying what it
    /// counted however the roll is later corrected.
    /// </summary>
    public int ProductId { get; set; }

    public Product Product { get; set; } = null!;

    /// <summary>
    /// عدد الأكياس المنتجة من الرول — every bag entered so far, the total of
    /// <see cref="Additions"/> unless a correction has set it since.
    /// </summary>
    public int BagCount { get; set; }

    /// <summary>
    /// عدد الصحون المنتجة من الرول — plates, boxes or clamshells.
    /// <c>BagCount × product.PiecesPerBag</c>, worked out at save and then frozen.
    ///
    /// The one derived number this design stores. <c>PiecesPerBag</c> is master data
    /// and master data gets edited, so a live formula would let a change made next year
    /// rewrite what last year produced (specification section 0.1). Never typed, so it
    /// still cannot be mistyped.
    /// </summary>
    public int PieceCount { get; set; }

    /// <summary>وزن الصحن المنتج، غرام — measured again after forming. A gap against the roll's sample points at a forming problem.</summary>
    public decimal PieceWeight { get; set; }

    /// <summary>وزن الكيس المنتج الواحد، كغم.</summary>
    public decimal BagWeight { get; set; }

    /// <summary>
    /// نسبة الإمتصاص للصحن المنتج % — ABS recipes only. Zero for Normal, and a value
    /// above zero on a Normal roll is refused: absorbency comes from what was mixed,
    /// so a Normal roll cannot have absorbed anything.
    /// </summary>
    public decimal AbsorbentPercentage { get; set; }

    /// <summary>Who entered the first bags, and when — the moment the weights were taken.</summary>
    public int TestedByUserId { get; set; }

    public DateTimeOffset TestedAt { get; set; }

    /// <summary>
    /// When the last entry was made, after the roll came out, and by whom. Null while bags
    /// may still be added. Only a closed count says what the run made in full, so the
    /// scrap and the yield wait for it: worked out from half a count, the rest of the roll
    /// would read as lost.
    /// </summary>
    public DateTimeOffset? CountClosedAt { get; set; }

    public int? CountClosedByUserId { get; set; }

    /// <summary>Each entry of bags, in the order they were made.</summary>
    public List<ThermoBagAddition> Additions { get; set; } = [];

    public string? Notes { get; set; }

    /// <summary>
    /// The last time the counts were corrected, by whom and why (specification section
    /// 19.27). Each correction before it is a line in the audit log, with the figures it
    /// replaced.
    /// </summary>
    public DateTimeOffset? CorrectedAt { get; set; }

    public int? CorrectedByUserId { get; set; }

    public string? CorrectionReason { get; set; }
}
