using ClosedXML.Excel;
using Colors.Application.Features.Production;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Reports;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Production;
using Colors.Infrastructure.Services.Reports;
using Colors.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// The recipe on the extruder and its settings preset, chosen before any roll is logged
/// (specification section 19.80).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class ExtruderPresetTests(DatabaseFixture fixture)
{
    private sealed record Factory(FactoryData.Ids Ids, RecipeVersion Normal, RecipeVersion Absorbent, int ColourId);

    private static async Task<Factory> SetupAsync(ColorsDbContext db, string suffix)
    {
        var ids = await FactoryData.CreateAsync(db, suffix);
        RecipeFamily Family(string name) => new()
        {
            Name = $"{name} {suffix}",
            Code = "N",
            Versions =
            [
                new RecipeVersion
                {
                    RecipeNumber = TestSequences.NextRecipeNumber(),
                    VersionNumber = 1,
                    Status = RecipeVersionStatus.Current,
                    CreatedByUserId = ids.UserId,
                    CreatedAt = DateTimeOffset.UtcNow,
                },
            ],
        };
        var normal = Family("Normal");
        var absorbent = Family("Absorbent");
        db.RecipeFamilies.AddRange(normal, absorbent);
        await db.SaveChangesAsync();
        var colour = await TestSequences.ColourAsync(db);
        return new Factory(ids, normal.Versions[0], absorbent.Versions[0], colour.Id);
    }

    private static ExtruderSetupService Setups(ColorsDbContext db) => new(db, TimeProvider.System);

    private static async Task<(string? Refused, RollDto? Roll)> LogAsync(ColorsDbContext db, Factory f, RecipeVersion recipe)
    {
        var result = await new ProductionService(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System)
            .CreateRollAsync(
                new CreateRollRequest(f.Ids.ShiftLineId, recipe.Id, f.ColourId, null, null, null), f.Ids.UserId);
        return (result.MessageCode, result.Value);
    }

    private static SaveExtruderPresetRequest Preset(RecipeVersion recipe, string name, decimal pressure = 120m) =>
        new(recipe.RecipeFamilyId, name, pressure, 185.5m, 42m, 18m);

    private static async Task<ExtruderPresetDto> AddAsync(ColorsDbContext db, Factory f, SaveExtruderPresetRequest request)
    {
        var added = await Setups(db).AddPresetAsync(request, f.Ids.UserId);
        Assert.True(added.IsSuccess, added.Message);
        return added.Value!;
    }

    [Fact]
    public async Task A_roll_waits_for_the_recipe_and_then_for_its_preset_and_again_when_the_recipe_changes()
    {
        await using var db = fixture.CreateContext();
        var f = await SetupAsync(db, "XP1");
        var setups = Setups(db);
        var line = f.Ids.ShiftLineId;
        var normal = await AddAsync(db, f, Preset(f.Normal, "Standard"));

        Assert.Equal("roll.needsRecipe", (await LogAsync(db, f, f.Normal)).Refused);
        Assert.Equal(
            "extruderSetup.recipeFirst",
            (await setups.ChoosePresetAsync(line, new ChooseExtruderPresetRequest(normal.Id), f.Ids.UserId)).MessageCode);

        // The recipe alone is not enough.
        Assert.True((await setups.SetRecipeAsync(line, new SetExtruderRecipeRequest(f.Normal.Id), f.Ids.UserId)).IsSuccess);
        Assert.Equal("roll.needsPreset", (await LogAsync(db, f, f.Normal)).Refused);

        var chosen = await setups.ChoosePresetAsync(line, new ChooseExtruderPresetRequest(normal.Id), f.Ids.UserId);
        Assert.Equal((normal.Id, 185.5m), (chosen.Value!.Now!.PresetId, chosen.Value.Now.AverageHeat));
        // The recipe and then its preset are one setting of the machine, not two.
        Assert.Single(chosen.Value.Changes);
        Assert.NotNull((await LogAsync(db, f, f.Normal)).Roll);

        // A tablet still showing another recipe is told, not given this one.
        Assert.Equal("roll.recipeChanged", (await LogAsync(db, f, f.Absorbent)).Refused);

        // A new recipe takes the preset off, and another recipe's preset is not one of its own.
        var changed = await setups.SetRecipeAsync(line, new SetExtruderRecipeRequest(f.Absorbent.Id), f.Ids.UserId);
        Assert.Null(changed.Value!.Now!.PresetId);
        Assert.Equal("roll.needsPreset", (await LogAsync(db, f, f.Absorbent)).Refused);
        Assert.Equal(
            "extruderSetup.presetOfAnotherRecipe",
            (await setups.ChoosePresetAsync(line, new ChooseExtruderPresetRequest(normal.Id), f.Ids.UserId)).MessageCode);

        var absorbent = await AddAsync(db, f, Preset(f.Absorbent, "Standard"));
        Assert.True((await setups.ChoosePresetAsync(line, new ChooseExtruderPresetRequest(absorbent.Id), f.Ids.UserId)).IsSuccess);
        Assert.NotNull((await LogAsync(db, f, f.Absorbent)).Roll);
    }

    [Fact]
    public async Task Correcting_the_preset_on_the_machine_changes_the_rolls_after_and_not_the_ones_before()
    {
        await using var db = fixture.CreateContext();
        var f = await SetupAsync(db, "XP2");
        var setups = Setups(db);
        var line = f.Ids.ShiftLineId;
        var preset = await AddAsync(db, f, Preset(f.Normal, "Standard"));
        await setups.SetRecipeAsync(line, new SetExtruderRecipeRequest(f.Normal.Id), f.Ids.UserId);
        await setups.ChoosePresetAsync(line, new ChooseExtruderPresetRequest(preset.Id), f.Ids.UserId);
        var before = (await LogAsync(db, f, f.Normal)).Roll!;

        // A new name alone is no change of the machine.
        await setups.UpdatePresetAsync(preset.Id, Preset(f.Normal, "Everyday"), f.Ids.UserId);
        Assert.Single((await setups.GetLineSetupAsync(line)).Value!.Changes);

        var corrected = await setups.UpdatePresetAsync(preset.Id, Preset(f.Normal, "Everyday", 130m), f.Ids.UserId);
        Assert.True(corrected.IsSuccess, corrected.Message);
        var after = (await LogAsync(db, f, f.Normal)).Roll!;

        var report = (await new ExtruderShiftReportService(db).GetAsync(f.Ids.ShiftReportId)).Value!;
        Assert.Null(report.Settings);
        Assert.Collection(
            report.Setups!,
            first => Assert.Equal(("Everyday", 120m, before.RollNumber), (first.PresetName, first.Pressure, Assert.Single(first.RollNumbers))),
            second => Assert.Equal((130m, after.RollNumber), (second.Pressure, Assert.Single(second.RollNumbers))));

        using var book = new XLWorkbook(new MemoryStream(new ExtruderShiftReportExcel().Build(report, TimeSpan.Zero)));
        Assert.Contains(book.Worksheet(1).CellsUsed(), c => c.GetString().EndsWith("· Everyday", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_preset_needs_its_four_figures_and_a_name_of_its_own_and_is_not_removed_while_in_use()
    {
        await using var db = fixture.CreateContext();
        var f = await SetupAsync(db, "XP3");
        var setups = Setups(db);
        var line = f.Ids.ShiftLineId;

        async Task<string?> RefusedAsync(SaveExtruderPresetRequest request) =>
            (await setups.AddPresetAsync(request, f.Ids.UserId)).MessageCode;

        Assert.Equal("shift.badExtruderSetting", await RefusedAsync(Preset(f.Normal, "A", 0m)));
        Assert.Equal("shift.badExtruderSetting", await RefusedAsync(Preset(f.Normal, "A") with { Speed = null }));
        Assert.Equal("extruderPreset.name", await RefusedAsync(Preset(f.Normal, " ")));

        var preset = await AddAsync(db, f, Preset(f.Normal, "Standard"));
        Assert.Equal("extruderPreset.nameTaken", await RefusedAsync(Preset(f.Normal, "standard")));
        // The same name for another recipe is another preset.
        await AddAsync(db, f, Preset(f.Absorbent, "Standard"));

        await setups.SetRecipeAsync(line, new SetExtruderRecipeRequest(f.Normal.Id), f.Ids.UserId);
        await setups.ChoosePresetAsync(line, new ChooseExtruderPresetRequest(preset.Id), f.Ids.UserId);
        Assert.Equal("extruderPreset.onTheMachine", (await setups.RemovePresetAsync(preset.Id)).MessageCode);

        await setups.SetRecipeAsync(line, new SetExtruderRecipeRequest(f.Absorbent.Id), f.Ids.UserId);
        Assert.True((await setups.RemovePresetAsync(preset.Id)).IsSuccess);
        Assert.DoesNotContain(await setups.GetPresetsAsync(), p => p.Id == preset.Id);
        // Kept for what was made with it, and its name free for a new one.
        Assert.True(await db.ExtruderPresets.AnyAsync(p => p.Id == preset.Id));
        await AddAsync(db, f, Preset(f.Normal, "Standard"));
    }

    [Fact]
    public async Task Only_a_line_that_makes_rolls_is_set_and_only_to_a_recipe_in_production()
    {
        await using var db = fixture.CreateContext();
        var f = await SetupAsync(db, "XP4");
        var setups = Setups(db);

        Assert.Equal(
            "extruderSetup.lineMakesNoRolls",
            (await setups.SetRecipeAsync(
                f.Ids.ThermoShiftLineId, new SetExtruderRecipeRequest(f.Normal.Id), f.Ids.UserId)).MessageCode);

        f.Normal.Status = RecipeVersionStatus.Draft;
        await db.SaveChangesAsync();
        Assert.Equal(
            "extruderSetup.chooseRecipe",
            (await setups.SetRecipeAsync(
                f.Ids.ShiftLineId, new SetExtruderRecipeRequest(f.Normal.Id), f.Ids.UserId)).MessageCode);
    }
}
