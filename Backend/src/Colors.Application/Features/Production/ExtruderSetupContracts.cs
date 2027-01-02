using Colors.Application.Common.Models;

namespace Colors.Application.Features.Production;

// What the extruder is running: the recipe and the settings preset chosen for it, and the
// presets themselves. Specification section 19.80.

/// <summary>A named set of machine settings for one main recipe.</summary>
public sealed record ExtruderPresetDto(
    int Id,
    int RecipeFamilyId,
    string RecipeFamilyName,
    string Name,
    decimal Pressure,
    decimal AverageHeat,
    decimal Speed,
    decimal TensionSpeed);

/// <summary>Adds a preset, or corrects one. Nullable so a box left empty is refused by name.</summary>
public sealed record SaveExtruderPresetRequest(
    // Read when it is added. A preset stays with the recipe it was made for.
    int RecipeFamilyId,
    string? Name,
    decimal? Pressure,
    decimal? AverageHeat,
    decimal? Speed,
    decimal? TensionSpeed);

/// <summary>What the extruder is running on one line of a shift, and every change of it.</summary>
public sealed record ExtruderLineSetupDto(
    int ShiftLineId,
    // Null until somebody chooses the recipe — every shift starts with nothing set.
    ExtruderSetupDto? Now,
    // Newest first, the one now included.
    IReadOnlyList<ExtruderSetupDto> Changes);

public sealed record ExtruderSetupDto(
    int Id,
    int RecipeVersionId,
    int RecipeNumber,
    int RecipeFamilyId,
    string RecipeFamilyName,
    // Null until the preset is chosen for the recipe. No roll is logged until then.
    int? PresetId,
    string? PresetName,
    // The preset's figures as they were when it was chosen.
    decimal? Pressure,
    decimal? AverageHeat,
    decimal? Speed,
    decimal? TensionSpeed,
    string SetByName,
    DateTimeOffset SetAt);

public sealed record SetExtruderRecipeRequest(int RecipeVersionId);

public sealed record ChooseExtruderPresetRequest(int PresetId);

/// <summary>The extruder's recipe, and its settings presets.</summary>
public interface IExtruderSetupService
{
    /// <summary>The presets in use, by recipe and then by name.</summary>
    Task<IReadOnlyList<ExtruderPresetDto>> GetPresetsAsync(CancellationToken cancellationToken = default);

    Task<Result<ExtruderPresetDto>> AddPresetAsync(
        SaveExtruderPresetRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Corrects a preset. If it is the one on the machine, the new figures go on the machine
    /// too, for the rolls from now on; the ones already made keep what they were made with.
    /// </summary>
    Task<Result<ExtruderPresetDto>> UpdatePresetAsync(
        int presetId,
        SaveExtruderPresetRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Takes a preset off the list. Rolls made with it keep it.</summary>
    Task<Result<bool>> RemovePresetAsync(int presetId, CancellationToken cancellationToken = default);

    Task<Result<ExtruderLineSetupDto>> GetLineSetupAsync(
        int shiftLineId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the recipe the extruder is running. Another recipe takes the preset off: its own
    /// has to be chosen before the next roll.
    /// </summary>
    Task<Result<ExtruderLineSetupDto>> SetRecipeAsync(
        int shiftLineId,
        SetExtruderRecipeRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Chooses one of the presets of the recipe that is running.</summary>
    Task<Result<ExtruderLineSetupDto>> ChoosePresetAsync(
        int shiftLineId,
        ChooseExtruderPresetRequest request,
        int userId,
        CancellationToken cancellationToken = default);
}
