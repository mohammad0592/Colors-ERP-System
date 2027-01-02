using Colors.Application.Common.Models;
using Colors.Application.Features.Production;
using Colors.Domain.Entities.Production;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Common;

/// <summary>
/// What the operator does before a roll: says which recipe the extruder is running and which
/// settings preset it runs it with (specification section 19.80). No roll is logged without.
/// </summary>
public static class ExtruderSetups
{
    /// <summary>
    /// Sets the machine to the roll's recipe if it is not already, then logs the roll — for
    /// the tests that are about something else. <c>ExtruderPresetTests</c> covers the setting.
    /// </summary>
    public static async Task<Result<RollDto>> LogRollAsync(
        this IProductionService production,
        ColorsDbContext db,
        CreateRollRequest request,
        int userId)
    {
        await RunAsync(db, request.ShiftLineId, request.RecipeVersionId, userId);
        return await production.CreateRollAsync(request, userId);
    }

    public static async Task RunAsync(ColorsDbContext db, int shiftLineId, int recipeVersionId, int userId)
    {
        var now = await db.ExtruderSetups
            .Where(s => s.ShiftLineId == shiftLineId)
            .OrderByDescending(s => s.SetAt)
            .ThenByDescending(s => s.Id)
            .Select(s => new { s.RecipeVersionId, s.PresetId })
            .FirstOrDefaultAsync();
        if (now is { PresetId: not null } && now.RecipeVersionId == recipeVersionId)
        {
            return;
        }

        var familyId = await db.RecipeVersions
            .Where(v => v.Id == recipeVersionId)
            .Select(v => v.RecipeFamilyId)
            .SingleAsync();
        var setup = new ExtruderSetup
        {
            ShiftLineId = shiftLineId,
            RecipeVersionId = recipeVersionId,
            SetByUserId = userId,
            SetAt = DateTimeOffset.UtcNow,
        };
        var preset = new ExtruderPreset
        {
            RecipeFamilyId = familyId,
            // Its own name each time: two of one recipe may not share one.
            Name = $"Preset {Guid.NewGuid():N}",
            Pressure = 120m,
            AverageHeat = 185m,
            Speed = 42.5m,
            TensionSpeed = 18m,
            CreatedByUserId = userId,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.ExtruderPresets.Add(preset);
        await db.SaveChangesAsync();

        setup.Use(preset);
        db.ExtruderSetups.Add(setup);
        await db.SaveChangesAsync();
    }
}
