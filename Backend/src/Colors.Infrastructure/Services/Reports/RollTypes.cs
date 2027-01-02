using Colors.Application.Features.Reports;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Reports;

/// <summary>
/// The types to choose from, and the one each recipe counts as. The factory has three —
/// Normal, Lunch Box and Absorbent — but the recipe list also holds the two Black recipes
/// retired when black became a colour, kept because the rolls made to them still point
/// there. Those rolls were Normal and Absorbent ones, so that is what they count as.
/// </summary>
internal sealed record RollTypes(
    IReadOnlyList<MonthlyReportOptionDto> InUse,
    IReadOnlyDictionary<int, (int TypeId, string Name)> ByRecipe)
{
    public static async Task<RollTypes> LoadAsync(ColorsDbContext db, CancellationToken cancellationToken)
    {
        var recipes = await db.RecipeFamilies
            .OrderBy(f => f.Name)
            .Select(f => new { f.Id, f.Name, f.Code, f.IsActive })
            .ToListAsync(cancellationToken);

        return new RollTypes(
            recipes.Where(r => r.IsActive).Select(r => new MonthlyReportOptionDto(r.Id, r.Name)).ToList(),
            recipes.ToDictionary(
                r => r.Id,
                r =>
                {
                    // The same letters in the roll code — N, Abs — are the same kind of roll.
                    var now = r.IsActive ? r : recipes.FirstOrDefault(o => o.IsActive && o.Code == r.Code) ?? r;
                    return (now.Id, now.Name);
                }));
    }

    public string NameOf(int recipeId) => ByRecipe[recipeId].Name;

    /// <summary>Every recipe that counts as the type chosen. None chosen, none needed.</summary>
    public List<int> Of(int? typeId) =>
        ByRecipe.Where(r => r.Value.TypeId == typeId).Select(r => r.Key).ToList();
}
