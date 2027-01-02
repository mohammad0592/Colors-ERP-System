using Colors.Domain.Entities.Recipes;
using Colors.Domain.Entities.Shifts;

namespace Colors.Domain.Entities.Production;

/// <summary>
/// What the extruder is running on one shift: the recipe, and the settings preset chosen for
/// it (specification section 19.80).
///
/// Each change is a row rather than one overwritten, as on the thermo (19.49): the setup now
/// is the line's latest row, and a new shift is a new line with no rows, so nothing is logged
/// under yesterday's recipe without anybody having said so. Every roll names the row it was
/// made under, which is how a bad roll is traced to the way the machine ran.
/// </summary>
public class ExtruderSetup
{
    public int Id { get; set; }

    /// <summary>The extruder's part of the shift.</summary>
    public int ShiftLineId { get; set; }

    public ShiftLine ShiftLine { get; set; } = null!;

    public int RecipeVersionId { get; set; }

    public RecipeVersion RecipeVersion { get; set; } = null!;

    /// <summary>Null from the recipe being chosen until its preset is; no roll is logged meanwhile.</summary>
    public int? PresetId { get; set; }

    public ExtruderPreset? Preset { get; set; }

    // The preset's figures as they were then. Copied, because a preset can be corrected later
    // and the rolls already made were not made with the new figures.

    public decimal? Pressure { get; set; }

    public decimal? AverageHeat { get; set; }

    public decimal? Speed { get; set; }

    public decimal? TensionSpeed { get; set; }

    public int SetByUserId { get; set; }

    public DateTimeOffset SetAt { get; set; }

    /// <summary>Puts a preset on the machine, with its figures as they stand.</summary>
    public void Use(ExtruderPreset preset)
    {
        PresetId = preset.Id;
        Preset = preset;
        Pressure = preset.Pressure;
        AverageHeat = preset.AverageHeat;
        Speed = preset.Speed;
        TensionSpeed = preset.TensionSpeed;
    }

    /// <summary>It is this preset with these figures already, so choosing it changes nothing.</summary>
    public bool Runs(ExtruderPreset preset) =>
        PresetId == preset.Id
        && Pressure == preset.Pressure
        && AverageHeat == preset.AverageHeat
        && Speed == preset.Speed
        && TensionSpeed == preset.TensionSpeed;
}
