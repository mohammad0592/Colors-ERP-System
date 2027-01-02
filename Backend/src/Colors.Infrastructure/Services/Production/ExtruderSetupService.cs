using Colors.Application.Common.Models;
using Colors.Application.Features.Production;
using Colors.Domain.Common;
using Colors.Domain.Entities.Production;
using Colors.Domain.Entities.Shifts;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Production;

/// <summary>
/// The recipe the extruder is running and the settings it runs it with (specification
/// section 19.80). Chosen once for the shift and changed when the machine is, and every roll
/// logged takes both — the extruder's side of what 19.49 did for the thermo's product.
/// </summary>
public class ExtruderSetupService(ColorsDbContext db, TimeProvider timeProvider) : IExtruderSetupService
{
    private const int NameLength = 60;

    public async Task<IReadOnlyList<ExtruderPresetDto>> GetPresetsAsync(
        CancellationToken cancellationToken = default) =>
        (await db.ExtruderPresets
            .Include(p => p.RecipeFamily)
            .Where(p => p.IsActive && p.RecipeFamily.IsActive)
            .OrderBy(p => p.RecipeFamily.Name)
            .ThenBy(p => p.Name)
            .ToListAsync(cancellationToken))
        .Select(ToDto)
        .ToList();

    public async Task<Result<ExtruderPresetDto>> AddPresetAsync(
        SaveExtruderPresetRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var family = await db.RecipeFamilies
            .FirstOrDefaultAsync(f => f.Id == request.RecipeFamilyId && f.IsActive, cancellationToken);
        if (family is null)
        {
            return InvalidPreset("Choose the recipe these settings are for.", "extruderPreset.chooseRecipe");
        }

        if (await PresetErrorAsync(request, family.Id, exceptId: null, cancellationToken) is { } error)
        {
            return error;
        }

        var preset = new ExtruderPreset
        {
            RecipeFamilyId = family.Id,
            RecipeFamily = family,
            CreatedByUserId = userId,
            CreatedAt = timeProvider.GetUtcNow(),
        };
        Fill(preset, request);
        db.ExtruderPresets.Add(preset);
        await db.SaveChangesAsync(cancellationToken);

        return Result<ExtruderPresetDto>.Success(ToDto(preset));
    }

    public async Task<Result<ExtruderPresetDto>> UpdatePresetAsync(
        int presetId,
        SaveExtruderPresetRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var preset = await FindPresetAsync(presetId, cancellationToken);
        if (preset is null)
        {
            return Result<ExtruderPresetDto>.Failure(
                ErrorCode.NotFound, "This settings preset does not exist.", "extruderPreset.notFound");
        }

        if (await PresetErrorAsync(request, preset.RecipeFamilyId, preset.Id, cancellationToken) is { } error)
        {
            return error;
        }

        var running = await RunningAsync(preset.Id, cancellationToken);
        Fill(preset, request);

        // On the machine now, so the corrected figures go on it too. A row of its own: the
        // rolls made so far keep naming the one with the figures they were made with.
        foreach (var setup in running.Where(s => !s.Runs(preset)))
        {
            AddSetup(setup.ShiftLineId, setup.RecipeVersionId, userId).Use(preset);
        }

        await db.SaveChangesAsync(cancellationToken);

        return Result<ExtruderPresetDto>.Success(ToDto(preset));
    }

    public async Task<Result<bool>> RemovePresetAsync(
        int presetId,
        CancellationToken cancellationToken = default)
    {
        var preset = await FindPresetAsync(presetId, cancellationToken);
        if (preset is null)
        {
            return Result<bool>.Failure(
                ErrorCode.NotFound, "This settings preset does not exist.", "extruderPreset.notFound");
        }

        if ((await RunningAsync(preset.Id, cancellationToken)).Count > 0)
        {
            return Result<bool>.Failure(
                ErrorCode.ValidationFailed,
                $"{preset.Name} is on the machine now. Choose another preset before removing it.",
                "extruderPreset.onTheMachine",
                preset.Name);
        }

        // Kept, off the list: the rolls made with it still name it.
        preset.IsActive = false;
        await db.SaveChangesAsync(cancellationToken);

        return Result<bool>.Success(true);
    }

    public async Task<Result<ExtruderLineSetupDto>> GetLineSetupAsync(
        int shiftLineId,
        CancellationToken cancellationToken = default)
    {
        if (!await db.ShiftLines.AnyAsync(l => l.Id == shiftLineId, cancellationToken))
        {
            return Result<ExtruderLineSetupDto>.Failure(
                ErrorCode.NotFound, "This line of the shift does not exist.", "shift.lineNotFound");
        }

        return await LineSetupAsync(shiftLineId, cancellationToken);
    }

    public async Task<Result<ExtruderLineSetupDto>> SetRecipeAsync(
        int shiftLineId,
        SetExtruderRecipeRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (await LineErrorAsync(shiftLineId, cancellationToken) is { } error)
        {
            return error;
        }

        var recipe = await db.RecipeVersions
            .Include(v => v.Family)
            .FirstOrDefaultAsync(v => v.Id == request.RecipeVersionId, cancellationToken);
        // The same recipes a roll may be made to: not a draft, which can still change, and
        // not one of a main recipe that is no longer used.
        if (recipe is null || recipe.Status == RecipeVersionStatus.Draft || !recipe.Family.IsActive)
        {
            return Invalid("Choose a recipe that is in production.", "extruderSetup.chooseRecipe");
        }

        var now = await CurrentAsync(shiftLineId, cancellationToken);
        if (now?.RecipeVersionId == recipe.Id)
        {
            return await LineSetupAsync(shiftLineId, cancellationToken);
        }

        if (now is not null && now.PresetId is null)
        {
            // Nothing was made under it — no roll is logged without a preset — so a recipe
            // chosen by mistake is put right rather than kept as a change of the machine.
            now.RecipeVersionId = recipe.Id;
            now.SetByUserId = userId;
            now.SetAt = timeProvider.GetUtcNow();
        }
        else
        {
            AddSetup(shiftLineId, recipe.Id, userId);
        }

        await db.SaveChangesAsync(cancellationToken);

        return await LineSetupAsync(shiftLineId, cancellationToken);
    }

    public async Task<Result<ExtruderLineSetupDto>> ChoosePresetAsync(
        int shiftLineId,
        ChooseExtruderPresetRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (await LineErrorAsync(shiftLineId, cancellationToken) is { } error)
        {
            return error;
        }

        var now = await CurrentAsync(shiftLineId, cancellationToken);
        if (now is null)
        {
            return Invalid("Choose the recipe first, then its settings preset.", "extruderSetup.recipeFirst");
        }

        var preset = await FindPresetAsync(request.PresetId, cancellationToken);
        // Another tablet may have changed the recipe since this list was opened.
        if (preset is null || preset.RecipeFamilyId != now.RecipeVersion.RecipeFamilyId)
        {
            return Invalid(
                $"Choose one of the settings presets of {now.RecipeVersion.Family.Name}.",
                "extruderSetup.presetOfAnotherRecipe",
                now.RecipeVersion.Family.Name);
        }

        if (!now.Runs(preset))
        {
            if (now.PresetId is null)
            {
                now.SetByUserId = userId;
                now.SetAt = timeProvider.GetUtcNow();
                now.Use(preset);
            }
            else
            {
                AddSetup(shiftLineId, now.RecipeVersionId, userId).Use(preset);
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        return await LineSetupAsync(shiftLineId, cancellationToken);
    }

    private ExtruderSetup AddSetup(int shiftLineId, int recipeVersionId, int userId)
    {
        var setup = new ExtruderSetup
        {
            ShiftLineId = shiftLineId,
            RecipeVersionId = recipeVersionId,
            SetByUserId = userId,
            SetAt = timeProvider.GetUtcNow(),
        };
        db.ExtruderSetups.Add(setup);
        return setup;
    }

    private Task<ExtruderPreset?> FindPresetAsync(int presetId, CancellationToken cancellationToken) =>
        db.ExtruderPresets
            .Include(p => p.RecipeFamily)
            .FirstOrDefaultAsync(p => p.Id == presetId && p.IsActive, cancellationToken);

    private Task<ExtruderSetup?> CurrentAsync(int shiftLineId, CancellationToken cancellationToken) =>
        Changes(db, shiftLineId)
            .Include(s => s.RecipeVersion).ThenInclude(v => v.Family)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>A line's setups, newest first: the first is the one on the machine.</summary>
    internal static IQueryable<ExtruderSetup> Changes(ColorsDbContext db, int shiftLineId) =>
        db.ExtruderSetups
            .Where(s => s.ShiftLineId == shiftLineId)
            .OrderByDescending(s => s.SetAt)
            .ThenByDescending(s => s.Id);

    /// <summary>Where a preset is on the machine now: on a shift that is running, and the latest there.</summary>
    private async Task<IReadOnlyList<ExtruderSetup>> RunningAsync(
        int presetId,
        CancellationToken cancellationToken)
    {
        var lines = await db.ShiftLines
            .Where(l => l.ShiftReport.Status == ShiftReportStatus.Open && l.ProductionLine.MakesRolls)
            .Select(l => l.Id)
            .ToListAsync(cancellationToken);

        var running = new List<ExtruderSetup>();
        foreach (var line in lines)
        {
            if (await Changes(db, line).FirstOrDefaultAsync(cancellationToken) is { } now && now.PresetId == presetId)
            {
                running.Add(now);
            }
        }

        return running;
    }

    private static void Fill(ExtruderPreset preset, SaveExtruderPresetRequest request)
    {
        preset.Name = request.Name!.Trim();
        // Rounded as the database will keep them, so "the same figures" compares like with like.
        preset.Pressure = Math.Round(request.Pressure!.Value, 2);
        preset.AverageHeat = Math.Round(request.AverageHeat!.Value, 2);
        preset.Speed = Math.Round(request.Speed!.Value, 2);
        preset.TensionSpeed = Math.Round(request.TensionSpeed!.Value, 2);
    }

    private async Task<Result<ExtruderPresetDto>?> PresetErrorAsync(
        SaveExtruderPresetRequest request,
        int recipeFamilyId,
        int? exceptId,
        CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > NameLength)
        {
            return InvalidPreset(
                $"Give the preset a name, up to {NameLength} characters.", "extruderPreset.name", $"{NameLength}");
        }

        // A zero typed to get past the check would be worse than a gap: it reads as a
        // reading. Two decimals are kept, so anything smaller would be stored as zero.
        decimal?[] figures = [request.Pressure, request.AverageHeat, request.Speed, request.TensionSpeed];
        if (figures.Any(figure => figure is null or < 0.01m or > 999_999m))
        {
            return InvalidPreset(
                "Pressure, average heat, speed and tension speed must each be above zero. Check the figures.",
                "shift.badExtruderSetting");
        }

        // Two of one name in the same list could not be told apart when choosing.
        var lower = name.ToLowerInvariant();
        var taken = await db.ExtruderPresets.AnyAsync(
            p => p.RecipeFamilyId == recipeFamilyId
                 && p.IsActive
                 && p.Id != exceptId
                 && p.Name.ToLower() == lower,
            cancellationToken);

        return taken
            ? InvalidPreset($"This recipe already has a preset called {name}.", "extruderPreset.nameTaken", name)
            : null;
    }

    private async Task<Result<ExtruderLineSetupDto>?> LineErrorAsync(
        int shiftLineId,
        CancellationToken cancellationToken)
    {
        ShiftLine? line = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .FirstOrDefaultAsync(l => l.Id == shiftLineId, cancellationToken);

        if (line is null)
        {
            return Invalid("Choose a line of an open shift.", "shift.chooseOpenLine");
        }

        if (!line.ProductionLine.MakesRolls)
        {
            return Invalid(
                $"{line.ProductionLine.Name} does not make rolls. Choose the extruder line.",
                "extruderSetup.lineMakesNoRolls",
                line.ProductionLine.Name);
        }

        // Set for the shift that is running: what a finished one ran is its history.
        return ShiftWork.AcceptsWork(line.ShiftReport.Status)
            ? null
            : Result<ExtruderLineSetupDto>.Failure(
                ErrorCode.ValidationFailed, ShiftWork.RefusalFor(line.ShiftReport));
    }

    private async Task<Result<ExtruderLineSetupDto>> LineSetupAsync(
        int shiftLineId,
        CancellationToken cancellationToken)
    {
        var rows = await Changes(db, shiftLineId)
            .AsNoTracking()
            .Include(s => s.RecipeVersion).ThenInclude(v => v.Family)
            .Include(s => s.Preset)
            .ToListAsync(cancellationToken);

        var userIds = rows.Select(s => s.SetByUserId).Distinct().ToList();
        var names = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        var changes = rows
            .Select(s => new ExtruderSetupDto(
                s.Id,
                s.RecipeVersionId,
                s.RecipeVersion.RecipeNumber,
                s.RecipeVersion.RecipeFamilyId,
                s.RecipeVersion.Family.Name,
                s.PresetId,
                s.Preset?.Name,
                s.Pressure,
                s.AverageHeat,
                s.Speed,
                s.TensionSpeed,
                names.GetValueOrDefault(s.SetByUserId, "—"),
                s.SetAt))
            .ToList();

        return Result<ExtruderLineSetupDto>.Success(
            new ExtruderLineSetupDto(shiftLineId, changes.FirstOrDefault(), changes));
    }

    private static ExtruderPresetDto ToDto(ExtruderPreset preset) => new(
        preset.Id,
        preset.RecipeFamilyId,
        preset.RecipeFamily.Name,
        preset.Name,
        preset.Pressure,
        preset.AverageHeat,
        preset.Speed,
        preset.TensionSpeed);

    private static Result<ExtruderLineSetupDto> Invalid(string message, string code, params string[] args) =>
        Result<ExtruderLineSetupDto>.Failure(ErrorCode.ValidationFailed, message, code, args);

    private static Result<ExtruderPresetDto> InvalidPreset(string message, string code, params string[] args) =>
        Result<ExtruderPresetDto>.Failure(ErrorCode.ValidationFailed, message, code, args);
}
