using Colors.Application.Common.Models;

namespace Colors.Application.Features.MasterData;

/// <summary>
/// The factory's general code for a kind of roll — a main recipe in a colour (specification
/// section 19.55).
/// </summary>
public sealed record RollGeneralCodeDto(
    int Id,
    int RecipeFamilyId,
    string RecipeFamilyName,
    int ColorId,
    string ColorName,
    string Code,
    string? ArabicName);

public sealed record SaveRollGeneralCodeRequest(int RecipeFamilyId, int ColorId, string Code, string? ArabicName);

/// <summary>
/// The factory's list of roll general codes. Read by anyone signed in; changed by the
/// administrator, like the rest of the master data.
/// </summary>
public interface IRollGeneralCodeService
{
    Task<IReadOnlyList<RollGeneralCodeDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<Result<RollGeneralCodeDto>> CreateAsync(
        SaveRollGeneralCodeRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<RollGeneralCodeDto>> UpdateAsync(
        int id,
        SaveRollGeneralCodeRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a code from the list. Rolls already made keep the code written on them; only
    /// rolls logged afterwards are made without it.
    /// </summary>
    Task<Result<bool>> DeleteAsync(int id, CancellationToken cancellationToken = default);
}
