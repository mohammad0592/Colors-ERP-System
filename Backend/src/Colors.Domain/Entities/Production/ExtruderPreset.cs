using Colors.Domain.Common;
using Colors.Domain.Entities.Recipes;

namespace Colors.Domain.Entities.Production;

/// <summary>
/// A set of machine settings the extruder runs one recipe with (specification section 19.80).
///
/// The machine is set the same way each time a recipe is run, so the figures are written down
/// once, under a name, and chosen — instead of typed again on every shift. It belongs to the
/// main recipe and not to one version of it: putting a new version into production changes the
/// mix a little and not how the machine is set, and would otherwise leave it with no presets.
/// </summary>
public class ExtruderPreset : MasterEntity
{
    public int RecipeFamilyId { get; set; }

    public RecipeFamily RecipeFamily { get; set; } = null!;

    public decimal Pressure { get; set; }

    public decimal AverageHeat { get; set; }

    public decimal Speed { get; set; }

    public decimal TensionSpeed { get; set; }

    public int CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
