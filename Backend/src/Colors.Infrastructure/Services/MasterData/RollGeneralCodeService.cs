using Colors.Application.Common.Models;
using Colors.Application.Features.MasterData;
using Colors.Domain.Entities.Recipes;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.MasterData;

/// <summary>The factory's list of roll general codes (specification section 19.55).</summary>
public class RollGeneralCodeService(ColorsDbContext db) : IRollGeneralCodeService
{
    private const int MaxCodeLength = 20;

    public async Task<IReadOnlyList<RollGeneralCodeDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.RollGeneralCodes
            .AsNoTracking()
            .Include(c => c.Family)
            .Include(c => c.Color)
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(c => c.Family.Name)
            .ThenBy(c => c.Code, StringComparer.Ordinal)
            .Select(ToDto)
            .ToList();
    }

    public async Task<Result<RollGeneralCodeDto>> CreateAsync(
        SaveRollGeneralCodeRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = Cleaned(request.Code);
        var error = await ErrorAsync(request, code, exceptId: null, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var row = new RollGeneralCode
        {
            RecipeFamilyId = request.RecipeFamilyId,
            ColorId = request.ColorId,
            Code = code,
            ArabicName = Trimmed(request.ArabicName),
        };
        db.RollGeneralCodes.Add(row);
        await db.SaveChangesAsync(cancellationToken);

        return Result<RollGeneralCodeDto>.Success(await LoadAsync(row.Id, cancellationToken));
    }

    public async Task<Result<RollGeneralCodeDto>> UpdateAsync(
        int id,
        SaveRollGeneralCodeRequest request,
        CancellationToken cancellationToken = default)
    {
        var row = await db.RollGeneralCodes.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (row is null)
        {
            return Result<RollGeneralCodeDto>.Failure(
                ErrorCode.NotFound, "This roll code does not exist.", "rollCode.notFound");
        }

        var code = Cleaned(request.Code);
        var error = await ErrorAsync(request, code, exceptId: id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        // Rolls already made keep the code written on them when they were logged.
        row.RecipeFamilyId = request.RecipeFamilyId;
        row.ColorId = request.ColorId;
        row.Code = code;
        row.ArabicName = Trimmed(request.ArabicName);
        await db.SaveChangesAsync(cancellationToken);

        return Result<RollGeneralCodeDto>.Success(await LoadAsync(id, cancellationToken));
    }

    public async Task<Result<bool>> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await db.RollGeneralCodes.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (row is null)
        {
            return Result<bool>.Failure(
                ErrorCode.NotFound, "This roll code does not exist.", "rollCode.notFound");
        }

        db.RollGeneralCodes.Remove(row);
        await db.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }

    private async Task<Result<RollGeneralCodeDto>?> ErrorAsync(
        SaveRollGeneralCodeRequest request,
        string code,
        int? exceptId,
        CancellationToken cancellationToken)
    {
        if (code.Length == 0)
        {
            return Invalid("Type the code.", "rollCode.codeRequired");
        }

        if (code.Length > MaxCodeLength)
        {
            return Invalid(
                $"A code is at most {MaxCodeLength} characters.",
                "rollCode.tooLong",
                MaxCodeLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (!await db.RecipeFamilies.AnyAsync(f => f.Id == request.RecipeFamilyId, cancellationToken))
        {
            return Invalid("Choose the main recipe.", "rollCode.recipeRequired");
        }

        if (!await db.Colors.AnyAsync(c => c.Id == request.ColorId, cancellationToken))
        {
            return Invalid("Choose the colour.", "rollCode.colourRequired");
        }

        var holder = await db.RollGeneralCodes
            .Where(c => c.Code == code && (exceptId == null || c.Id != exceptId))
            .Select(c => c.Family.Name + " " + c.Color.Name)
            .FirstOrDefaultAsync(cancellationToken);
        if (holder is not null)
        {
            return Invalid($"{code} is already the code for {holder} rolls.", "rollCode.codeTaken", code, holder);
        }

        var clash = await db.RollGeneralCodes.AnyAsync(
            c => c.RecipeFamilyId == request.RecipeFamilyId
                 && c.ColorId == request.ColorId
                 && (exceptId == null || c.Id != exceptId),
            cancellationToken);
        return clash
            ? Invalid(
                "This main recipe already has a code for that colour. Change that one instead.",
                "rollCode.kindTaken")
            : null;
    }

    private async Task<RollGeneralCodeDto> LoadAsync(int id, CancellationToken cancellationToken)
    {
        var row = await db.RollGeneralCodes
            .AsNoTracking()
            .Include(c => c.Family)
            .Include(c => c.Color)
            .SingleAsync(c => c.Id == id, cancellationToken);
        return ToDto(row);
    }

    /// <summary>Capitals with no spaces, as the codes are written.</summary>
    private static string Cleaned(string? code) =>
        string.Concat((code ?? string.Empty).Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static RollGeneralCodeDto ToDto(RollGeneralCode c) =>
        new(c.Id, c.RecipeFamilyId, c.Family.Name, c.ColorId, c.Color.Name, c.Code, c.ArabicName);

    private static Result<RollGeneralCodeDto> Invalid(string message, string code, params string[] args) =>
        Result<RollGeneralCodeDto>.Failure(ErrorCode.ValidationFailed, message, code, args);
}
