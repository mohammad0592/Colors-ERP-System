using Colors.Application.Features.Recipes;
using Colors.Domain.Entities.Recipes;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Recipes;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// The roll formulas (specification section 19.52): a mixture whose shares add up to 100%,
/// talc on top, one current version per main recipe and colour, and every earlier version kept.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class RollFormulaTests(DatabaseFixture fixture)
{
    private static RollFormulaService NewService(ColorsDbContext db) => new(db, TimeProvider.System);

    private static async Task<int> FamilyAsync(ColorsDbContext db, string suffix)
    {
        var family = new RecipeFamily { Name = $"Formula family {suffix}", Code = $"F{suffix}" };
        db.RecipeFamilies.Add(family);
        await db.SaveChangesAsync();
        return family.Id;
    }

    [Fact]
    public async Task A_formula_is_kept_with_every_earlier_version()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "FRM1");
        var familyId = await FamilyAsync(db, "FRM1");
        var colour = await TestSequences.ColourAsync(db);
        var service = NewService(db);

        var first = await service.SaveAsync(
            new SaveRollFormulaRequest(familyId, colour.Id, null,
            [
                new(ids.GppsId, 98.5m, AddedOnTop: false, IsResin: true),
                new(ids.TalcId, 1.5m, AddedOnTop: false, IsResin: false),
            ]),
            ids.UserId);
        Assert.True(first.IsSuccess, first.Message);
        Assert.Equal(1, first.Value!.VersionNumber);

        // The talc goes on top: 0.4 kg on every 100 kg of mixture, not part of the 100%.
        var second = await service.SaveAsync(
            new SaveRollFormulaRequest(familyId, colour.Id, "Less talc",
            [
                new(ids.GppsId, 100m, AddedOnTop: false, IsResin: true),
                new(ids.TalcId, 0.4m, AddedOnTop: true, IsResin: false),
            ]),
            ids.UserId);
        Assert.True(second.IsSuccess, second.Message);
        Assert.Equal(2, second.Value!.VersionNumber);
        Assert.True(second.Value.IsCurrent);

        var history = await service.GetHistoryAsync(familyId, colour.Id);
        Assert.Equal([2, 1], history.Select(f => f.VersionNumber).ToList());
        Assert.False(history[1].IsCurrent);

        var current = (await service.GetCurrentAsync()).Single(f => f.RecipeFamilyId == familyId);
        Assert.Equal(2, current.VersionNumber);
        Assert.True(current.Ingredients.Single(i => i.MaterialId == ids.TalcId).AddedOnTop);
    }

    [Fact]
    public async Task The_mixture_must_add_up_to_100_and_hold_raw_material_only()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "FRM2");
        var familyId = await FamilyAsync(db, "FRM2");
        var colour = await TestSequences.ColourAsync(db);
        var service = NewService(db);

        var short100 = await service.SaveAsync(
            new SaveRollFormulaRequest(familyId, colour.Id, null,
                [new(ids.GppsId, 98m, false, true), new(ids.TalcId, 1.5m, false, false)]),
            ids.UserId);
        Assert.Equal("formula.mixtureNot100", short100.MessageCode);

        // Talc on top does not count towards the 100%.
        var onTopCounted = await service.SaveAsync(
            new SaveRollFormulaRequest(familyId, colour.Id, null,
                [new(ids.GppsId, 99.5m, false, true), new(ids.TalcId, 0.5m, true, false)]),
            ids.UserId);
        Assert.Equal("formula.mixtureNot100", onTopCounted.MessageCode);

        var packing = await service.SaveAsync(
            new SaveRollFormulaRequest(familyId, colour.Id, null,
                [new(ids.GppsId, 90m, false, true), new(ids.LargeBagsId, 10m, false, false)]),
            ids.UserId);
        Assert.Equal("formula.rawMaterialOnly", packing.MessageCode);

        var resinOnTop = await service.SaveAsync(
            new SaveRollFormulaRequest(familyId, colour.Id, null,
                [new(ids.TalcId, 100m, false, false), new(ids.GppsId, 1m, true, true)]),
            ids.UserId);
        Assert.Equal("formula.resinOnTop", resinOnTop.MessageCode);

        Assert.False(await db.RollFormulas.AnyAsync(f => f.RecipeFamilyId == familyId));
    }

    [Fact]
    public async Task The_database_holds_one_current_formula_for_a_recipe_in_a_colour()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "FRM3");
        var familyId = await FamilyAsync(db, "FRM3");
        var colour = await TestSequences.ColourAsync(db);

        await NewService(db).SaveAsync(
            new SaveRollFormulaRequest(familyId, colour.Id, null, [new(ids.GppsId, 100m, false, true)]),
            ids.UserId);

        // Straight to the table, past the service.
        db.RollFormulas.Add(new RollFormula
        {
            RecipeFamilyId = familyId,
            ColorId = colour.Id,
            VersionNumber = 9,
            IsCurrent = true,
            CreatedByUserId = ids.UserId,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
