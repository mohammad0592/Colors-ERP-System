using Colors.Domain.Entities.MasterData;

namespace Colors.Domain.Entities.Recipes;

/// <summary>
/// What goes into the rolls of one main recipe in one colour (specification section 19.52):
/// the factory's own formula, as a share of the mixture, with the talc added on top.
///
/// Two stages, as the factory mixes it. First the mixture — GPPS (part of it recycled
/// material, for some colours), the colourant and the additives — whose shares add up to
/// 100%. A mixture of 1000 kg makes 1000 kg of rolls. Then the talc, added on top of every
/// 100% of mixture: 0.5 kg per 100 kg for the absorbent rolls, 0.4 for the others.
///
/// Written per colour, because the colour changes the formula — the colourant, and for white
/// and black the recycled share. Kept for reference beside the recipes (section 5), which
/// stay as they are.
///
/// Never overwritten. A change writes a new version and retires the one before, so what
/// the formula was on any day stays on record; only one version of a main recipe in a
/// colour is current, which the database sees to.
/// </summary>
public class RollFormula
{
    public int Id { get; set; }

    public int RecipeFamilyId { get; set; }

    public RecipeFamily Family { get; set; } = null!;

    public int ColorId { get; set; }

    public Color Color { get; set; } = null!;

    /// <summary>1, 2, 3 within the main recipe and colour.</summary>
    public int VersionNumber { get; set; }

    /// <summary>False once a newer version has replaced it.</summary>
    public bool IsCurrent { get; set; }

    public int CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? Notes { get; set; }

    public List<RollFormulaIngredient> Ingredients { get; set; } = [];
}
