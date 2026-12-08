using Colors.Application.Common.Models;
using Colors.Application.Features.Recipes;
using Colors.Domain.Entities.Recipes;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Recipes;

/// <summary>
/// The roll formulas — what goes into the rolls of a main recipe in a colour (specification
/// section 19.52). Kept for reference: nothing calculates from them yet.
/// </summary>
public class RollFormulaService(ColorsDbContext db, TimeProvider timeProvider) : IRollFormulaService
{
    /// <summary>
    /// How far the mixture may be from 100% and still be 100%. Shares written to three
    /// places, as the factory writes them — 73.875 — add up exactly; this only forgives a
    /// rounding in the last place.
    /// </summary>
    private const decimal Tolerance = 0.001m;

    public async Task<IReadOnlyList<RollFormulaDto>> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var formulas = await Query()
            .Where(f => f.IsCurrent)
            .OrderBy(f => f.Family.Name)
            .ThenBy(f => f.Color.Name)
            .ToListAsync(cancellationToken);

        return await ToDtosAsync(formulas, cancellationToken);
    }

    public async Task<IReadOnlyList<RollFormulaDto>> GetHistoryAsync(
        int recipeFamilyId,
        int colorId,
        CancellationToken cancellationToken = default)
    {
        var formulas = await Query()
            .Where(f => f.RecipeFamilyId == recipeFamilyId && f.ColorId == colorId)
            .OrderByDescending(f => f.VersionNumber)
            .ToListAsync(cancellationToken);

        return await ToDtosAsync(formulas, cancellationToken);
    }

    public async Task<Result<RollFormulaDto>> SaveAsync(
        SaveRollFormulaRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var family = await db.RecipeFamilies
            .FirstOrDefaultAsync(f => f.Id == request.RecipeFamilyId && f.IsActive, cancellationToken);
        if (family is null)
        {
            return Invalid("Choose a main recipe in use.", "formula.chooseRecipe");
        }

        var colour = await db.Colors
            .FirstOrDefaultAsync(c => c.Id == request.ColorId && c.IsActive, cancellationToken);
        if (colour is null)
        {
            return Invalid("Choose a colour in use.", "formula.chooseColour");
        }

        var ingredients = request.Ingredients ?? [];
        var mixture = ingredients.Where(i => !i.AddedOnTop).ToList();

        if (mixture.Count == 0)
        {
            return Invalid("A formula needs the materials of its mixture.", "formula.needsMixture");
        }

        if (ingredients.Any(i => i.Percentage <= 0))
        {
            return Invalid("Every material needs a share above nothing.", "formula.shareAboveNothing");
        }

        if (ingredients.Select(i => i.MaterialId).Distinct().Count() != ingredients.Count)
        {
            return Invalid("Each material appears once in a formula.", "formula.materialTwice");
        }

        if (ingredients.Any(i => i.AddedOnTop && i.IsResin))
        {
            return Invalid("The resin is part of the mixture, not added on top.", "formula.resinOnTop");
        }

        // The mixture is the 100% — its shares add up to it (section 19.52).
        var total = mixture.Sum(i => i.Percentage);
        if (Math.Abs(total - 100m) > Tolerance)
        {
            var shown = total.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            return Invalid(
                $"The mixture adds up to {shown}%. Its shares must add up to 100%.",
                "formula.mixtureNot100",
                shown);
        }

        // Raw material only: what goes into a roll is what is issued for the mix.
        var materialIds = ingredients.Select(i => i.MaterialId).ToList();
        var known = await db.Materials
            .Where(m => materialIds.Contains(m.Id) && m.IsActive && m.Category.IssuedOnTickets)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);
        if (known.Count != materialIds.Count)
        {
            return Invalid("Every material must be a raw material in use.", "formula.rawMaterialOnly");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var current = await db.RollFormulas
            .Where(f => f.RecipeFamilyId == family.Id && f.ColorId == colour.Id)
            .OrderByDescending(f => f.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

        // Retired first and saved, so the database never holds two current versions.
        if (current is not null && current.IsCurrent)
        {
            current.IsCurrent = false;
            await db.SaveChangesAsync(cancellationToken);
        }

        var formula = new RollFormula
        {
            RecipeFamilyId = family.Id,
            ColorId = colour.Id,
            VersionNumber = (current?.VersionNumber ?? 0) + 1,
            IsCurrent = true,
            CreatedByUserId = userId,
            CreatedAt = timeProvider.GetUtcNow(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            Ingredients = ingredients
                .Select(i => new RollFormulaIngredient
                {
                    MaterialId = i.MaterialId,
                    Percentage = i.Percentage,
                    AddedOnTop = i.AddedOnTop,
                    IsResin = i.IsResin,
                })
                .ToList(),
        };

        db.RollFormulas.Add(formula);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        db.ChangeTracker.Clear();
        var saved = await Query().FirstAsync(f => f.Id == formula.Id, cancellationToken);
        return Result<RollFormulaDto>.Success((await ToDtosAsync([saved], cancellationToken))[0]);
    }

    private IQueryable<RollFormula> Query() =>
        db.RollFormulas
            .Include(f => f.Family)
            .Include(f => f.Color)
            .Include(f => f.Ingredients).ThenInclude(i => i.Material)
            .AsSplitQuery();

    private async Task<List<RollFormulaDto>> ToDtosAsync(
        IReadOnlyCollection<RollFormula> formulas,
        CancellationToken cancellationToken)
    {
        var userIds = formulas.Select(f => f.CreatedByUserId).Distinct().ToList();
        var names = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        return formulas
            .Select(f => new RollFormulaDto(
                f.Id,
                f.RecipeFamilyId,
                f.Family.Name,
                f.Family.Code,
                f.Family.IsAbsorbent,
                f.ColorId,
                f.Color.Name,
                f.VersionNumber,
                f.IsCurrent,
                names.GetValueOrDefault(f.CreatedByUserId, "—"),
                f.CreatedAt,
                f.Notes,
                // The mixture first, the resin at its head, the largest share first; then
                // what goes on top.
                f.Ingredients
                    .OrderBy(i => i.AddedOnTop)
                    .ThenByDescending(i => i.IsResin)
                    .ThenByDescending(i => i.Percentage)
                    .Select(i => new RollFormulaIngredientDto(
                        i.MaterialId,
                        i.Material.Code,
                        i.Material.Name,
                        i.Percentage,
                        i.AddedOnTop,
                        i.IsResin,
                        i.Material.IsRecycledOutput))
                    .ToList()))
            .ToList();
    }

    private static Result<RollFormulaDto> Invalid(string message, string code, params string[] args) =>
        Result<RollFormulaDto>.Failure(ErrorCode.ValidationFailed, message, code, args);
}
