using Colors.Domain.Entities.MasterData;

namespace Colors.Domain.Entities.Recipes;

/// <summary>One material in a roll formula, at its share (specification section 19.52).</summary>
public class RollFormulaIngredient
{
    public int Id { get; set; }

    public int RollFormulaId { get; set; }

    public int MaterialId { get; set; }

    public Material Material { get; set; } = null!;

    /// <summary>
    /// For a mixture material, its share of the mixture, 0–100; the mixture's shares add up
    /// to 100. For one added on top, the kilograms added to every 100 kg of mixture.
    /// </summary>
    public decimal Percentage { get; set; }

    /// <summary>Added on top of the mixture — the talc — rather than part of it.</summary>
    public bool AddedOnTop { get; set; }

    /// <summary>
    /// Part of the resin: the GPPS, and the recycled material standing in for some of it.
    /// The formula is written as "GPPS 98.5% — 75% new, 25% recycled", and this is what lets
    /// the screen say it that way.
    /// </summary>
    public bool IsResin { get; set; }
}
