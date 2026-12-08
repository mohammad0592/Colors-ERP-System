using Colors.Application.Common.Models;

namespace Colors.Application.Features.Recipes;

// Shapes crossing the API for the roll formulas. Specification section 19.52.

public sealed record RollFormulaIngredientDto(
    int MaterialId,
    string MaterialCode,
    string MaterialName,
    // A mixture material's share of the mixture, or the kg added per 100 kg of mixture.
    decimal Percentage,
    bool AddedOnTop,
    bool IsResin,
    // The recycled material (section 19.48) — taken from containers of the formula's own
    // colour: white recycle for white rolls, black for black.
    bool IsRecycled = false);

/// <summary>One version of the formula of a main recipe in a colour.</summary>
public sealed record RollFormulaDto(
    int Id,
    int RecipeFamilyId,
    string RecipeFamilyName,
    string RecipeFamilyCode,
    bool IsAbsorbent,
    int ColorId,
    string ColorName,
    int VersionNumber,
    bool IsCurrent,
    string CreatedByName,
    DateTimeOffset CreatedAt,
    string? Notes,
    IReadOnlyList<RollFormulaIngredientDto> Ingredients);

public sealed record SaveRollFormulaIngredientRequest(
    int MaterialId,
    decimal Percentage,
    bool AddedOnTop,
    bool IsResin);

/// <summary>
/// A formula written or changed. It becomes the current version of its main recipe in its
/// colour; the one before is kept, retired.
/// </summary>
public sealed record SaveRollFormulaRequest(
    int RecipeFamilyId,
    int ColorId,
    string? Notes,
    IReadOnlyList<SaveRollFormulaIngredientRequest> Ingredients);

/// <summary>
/// The roll formulas (specification section 19.52). Declared here, implemented in
/// Infrastructure.
/// </summary>
public interface IRollFormulaService
{
    /// <summary>The current formula of every main recipe in every colour that has one.</summary>
    Task<IReadOnlyList<RollFormulaDto>> GetCurrentAsync(CancellationToken cancellationToken = default);

    /// <summary>Every version of one main recipe in one colour, newest first.</summary>
    Task<IReadOnlyList<RollFormulaDto>> GetHistoryAsync(
        int recipeFamilyId,
        int colorId,
        CancellationToken cancellationToken = default);

    /// <summary>Writes a new version and retires the current one, both or neither.</summary>
    Task<Result<RollFormulaDto>> SaveAsync(
        SaveRollFormulaRequest request,
        int userId,
        CancellationToken cancellationToken = default);
}
