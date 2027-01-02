using Colors.Application.Features.Inventory;
using Colors.Application.Features.MasterData;
using Colors.Application.Features.Production;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.MasterData;
using Colors.Infrastructure.Services.Production;
using Colors.IntegrationTests.Common;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// The factory's general code for each kind of roll (specification section 19.55): written
/// onto a roll when it is logged, kept if the list changes, absent where the list has none.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class RollGeneralCodeTests(DatabaseFixture fixture)
{
    private static ProductionService NewProduction(ColorsDbContext db) =>
        new(db, new BarcodeService(db, TimeProvider.System), TimeProvider.System);

    private static async Task<RecipeFamily> FamilyAsync(ColorsDbContext db, FactoryData.Ids ids, string suffix)
    {
        var family = new RecipeFamily
        {
            Name = $"Family {suffix}",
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
        db.RecipeFamilies.Add(family);
        await db.SaveChangesAsync();
        return family;
    }

    [Fact]
    public async Task A_roll_is_given_the_code_of_its_kind_and_keeps_it()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "RGC1");
        var family = await FamilyAsync(db, ids, "RGC1");
        var coded = await TestSequences.ColourAsync(db);
        var uncoded = await TestSequences.ColourAsync(db);
        var codes = new RollGeneralCodeService(db);

        // Cleaned as typed: capitals, no spaces.
        var code = await codes.CreateAsync(new SaveRollGeneralCodeRequest(family.Id, coded.Id, " shrgc1w ", "رول"));
        Assert.True(code.IsSuccess, code.Message);
        Assert.Equal("SHRGC1W", code.Value!.Code);

        var roll = await NewProduction(db).LogRollAsync(
            db, new CreateRollRequest(ids.ShiftLineId, family.Versions[0].Id, coded.Id, null, null, null), ids.UserId);
        Assert.True(roll.IsSuccess, roll.Message);
        Assert.Equal("SHRGC1W", roll.Value!.GeneralCode);

        // A kind with no code: the roll is still made, with none.
        var plain = await NewProduction(db).LogRollAsync(
            db, new CreateRollRequest(ids.ShiftLineId, family.Versions[0].Id, uncoded.Id, null, null, null), ids.UserId);
        Assert.True(plain.IsSuccess, plain.Message);
        Assert.Null(plain.Value!.GeneralCode);

        // The list changes; the roll already made keeps the code it was made under.
        var changed = await codes.UpdateAsync(
            code.Value.Id, new SaveRollGeneralCodeRequest(family.Id, coded.Id, "SHRGC9W", "رول"));
        Assert.True(changed.IsSuccess, changed.Message);
        Assert.Equal("SHRGC1W", (await NewProduction(db).GetRollAsync(roll.Value.Id)).Value!.GeneralCode);

        // Inventory's Rolls tab shows the roll's own code, and none where it has none.
        var stock = await new ProducedStockService(db, FactoryData.Clock).GetAsync(new ProducedStockFilter("Roll", Search: family.Name));
        Assert.Equal("SHRGC1W", stock.Items.Single(i => i.Id == roll.Value.Id).GeneralCode);
        Assert.Null(stock.Items.Single(i => i.Id == plain.Value.Id).GeneralCode);
    }

    [Fact]
    public async Task One_code_names_one_kind_of_roll()
    {
        await using var db = fixture.CreateContext();
        var ids = await FactoryData.CreateAsync(db, "RGC2");
        var family = await FamilyAsync(db, ids, "RGC2");
        var first = await TestSequences.ColourAsync(db);
        var second = await TestSequences.ColourAsync(db);
        var codes = new RollGeneralCodeService(db);

        Assert.True((await codes.CreateAsync(new SaveRollGeneralCodeRequest(family.Id, first.Id, "SHRGC2A", null))).IsSuccess);

        var sameCode = await codes.CreateAsync(new SaveRollGeneralCodeRequest(family.Id, second.Id, "SHRGC2A", null));
        Assert.Equal("rollCode.codeTaken", sameCode.MessageCode);

        var sameKind = await codes.CreateAsync(new SaveRollGeneralCodeRequest(family.Id, first.Id, "SHRGC2B", null));
        Assert.Equal("rollCode.kindTaken", sameKind.MessageCode);

        var blank = await codes.CreateAsync(new SaveRollGeneralCodeRequest(family.Id, second.Id, "  ", null));
        Assert.Equal("rollCode.codeRequired", blank.MessageCode);
    }
}
