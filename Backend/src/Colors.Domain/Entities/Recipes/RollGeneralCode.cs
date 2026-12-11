using Colors.Domain.Entities.MasterData;

namespace Colors.Domain.Entities.Recipes;

/// <summary>
/// The factory's general code for a kind of roll — a main recipe in a colour
/// (specification section 19.55): <c>SHN03W</c>, a white normal roll; <c>SHAB04B</c>, a
/// black absorbent one. It says what kind of roll it is, not which roll; the roll code and
/// the barcode say which.
///
/// Written onto each roll when it is logged, so a roll keeps the code it was made under if
/// the list changes later. Kept in the system and never printed on the roll's label.
/// </summary>
public class RollGeneralCode
{
    public int Id { get; set; }

    public int RecipeFamilyId { get; set; }

    public RecipeFamily Family { get; set; } = null!;

    public int ColorId { get; set; }

    public Color Color { get; set; } = null!;

    /// <summary>Unique: one code names one kind of roll.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The factory's own name for it, in Arabic — "رول عادي لون ابيض".</summary>
    public string? ArabicName { get; set; }
}
