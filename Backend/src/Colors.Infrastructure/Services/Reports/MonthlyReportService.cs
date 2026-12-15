using System.Globalization;
using Colors.Application.Common.Models;
using Colors.Application.Features.Reports;
using Colors.Domain.Common;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.MasterData;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Reports;

/// <summary>
/// What was made in a month, by general code and weight (specification section 19.69).
///
/// A month is the <b>production dates</b> in it, the day a shift belongs to, and never a
/// moment on the clock: the server knows no time zone, and a night shift ending on the first
/// is still the month before's work.
///
/// Only good production. A roll scrapped or a bag marked defective was made but is no use to
/// anybody, and one cancelled was never made; none of them is here. What was made and has
/// since been formed, sent out or written off at a stocktake still was made, and is.
/// </summary>
public class MonthlyReportService(ColorsDbContext db) : IMonthlyReportService
{
    /// <summary>Some things of one code, colour and type — several may share a row.</summary>
    private sealed record Made(
        string? Code,
        string? ProductName,
        string TypeName,
        string ColorName,
        int Count,
        decimal Weight,
        int Unweighed,
        int? Plates = null);

    public async Task<Result<MonthlyReportDto>> GetAsync(
        string month,
        MonthlyReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        if (!DateOnly.TryParseExact(
                month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
        {
            return Result<MonthlyReportDto>.Failure(
                ErrorCode.ValidationFailed, "Choose a month.", "reports.badMonth");
        }

        var next = first.AddMonths(1);
        var types = await TypesAsync(cancellationToken);
        var sections = new List<MonthlyReportSectionDto>();
        if (filter.Kind is null or MonthlyKind.Roll)
        {
            sections.Add(Section(MonthlyKind.Roll, await RollsAsync(first, next, filter, types, cancellationToken)));
        }

        if (filter.Kind is null or MonthlyKind.Bag or MonthlyKind.Pallet)
        {
            var codes = await ProductCodeBook.LoadAsync(db, cancellationToken);
            if (filter.Kind is not MonthlyKind.Pallet)
            {
                sections.Add(Section(MonthlyKind.Bag, await BagsAsync(first, next, filter, types, codes, cancellationToken)));
            }

            if (filter.Kind is not MonthlyKind.Bag)
            {
                sections.Add(Section(
                    MonthlyKind.Pallet, await PalletsAsync(first, next, filter, types, codes, cancellationToken)));
            }
        }

        return Result<MonthlyReportDto>.Success(new MonthlyReportDto(
            first,
            filter,
            sections,
            await db.Colors
                .Where(c => c.IsActive)
                .OrderBy(c => c.Name)
                .Select(c => new MonthlyReportOptionDto(c.Id, c.Name))
                .ToListAsync(cancellationToken),
            types.InUse));
    }

    /// <summary>
    /// The types to choose from, and the one each recipe counts as. The factory has three —
    /// Normal, Lunch Box and Absorbent — but the recipe list also holds the two Black recipes
    /// retired when black became a colour, kept because the rolls made to them still point
    /// there. Those rolls were Normal and Absorbent ones, so that is what they count as.
    /// </summary>
    private sealed record RollTypes(
        IReadOnlyList<MonthlyReportOptionDto> InUse,
        IReadOnlyDictionary<int, (int TypeId, string Name)> ByRecipe)
    {
        public string NameOf(int recipeId) => ByRecipe[recipeId].Name;

        /// <summary>Every recipe that counts as the type chosen. None chosen, none needed.</summary>
        public List<int> Of(int? typeId) =>
            ByRecipe.Where(r => r.Value.TypeId == typeId).Select(r => r.Key).ToList();
    }

    private async Task<RollTypes> TypesAsync(CancellationToken cancellationToken)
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

    private async Task<List<Made>> RollsAsync(
        DateOnly first,
        DateOnly next,
        MonthlyReportFilter filter,
        RollTypes types,
        CancellationToken cancellationToken)
    {
        var recipes = types.Of(filter.TypeId);
        var rolls = await db.Rolls
            .Where(r => r.ProductionDate >= first && r.ProductionDate < next)
            .Where(r => r.Status != RollStatus.Cancelled && r.Status != RollStatus.Scrapped)
            .Where(r => filter.ColorId == null || r.ColorId == filter.ColorId)
            .Where(r => filter.TypeId == null || recipes.Contains(r.RecipeVersion.RecipeFamilyId))
            .GroupBy(r => new { r.GeneralCode, Type = r.RecipeVersion.RecipeFamilyId, Colour = r.Color.Name })
            .Select(g => new
            {
                g.Key,
                Count = g.Count(),
                Weight = g.Sum(r => r.Weight ?? 0m),
                Unweighed = g.Count(r => r.Weight == null),
            })
            .ToListAsync(cancellationToken);

        return rolls
            .Select(r => new Made(r.Key.GeneralCode, null, types.NameOf(r.Key.Type), r.Key.Colour, r.Count, r.Weight, r.Unweighed))
            .ToList();
    }

    private async Task<List<Made>> BagsAsync(
        DateOnly first,
        DateOnly next,
        MonthlyReportFilter filter,
        RollTypes types,
        ProductCodeBook codes,
        CancellationToken cancellationToken)
    {
        var recipes = types.Of(filter.TypeId);

        // The shift the bag was counted on (section 19.51), not the one its roll went in on:
        // a roll formed across the last night of the month has bags in both months.
        var counted = db.ShiftLines
            .Where(l => l.ShiftReport.ProductionDate >= first && l.ShiftReport.ProductionDate < next)
            .Select(l => l.Id);

        var bags = await db.ProducedBags
            .Where(b => counted.Contains(b.ShiftLineId))
            .Where(b => b.Status != ProducedBagStatus.Cancelled && b.Status != ProducedBagStatus.Defective)
            .Where(b => filter.ColorId == null || b.ColorId == filter.ColorId)
            .Where(b => filter.TypeId == null
                        || recipes.Contains(b.ThermoProduction.Roll.RecipeVersion.RecipeFamilyId))
            .GroupBy(b => new
            {
                b.ProductId,
                ProductName = b.Product.Name,
                b.Product.IsAbsorbent,
                b.PieceCount,
                b.ColorId,
                ColourName = b.Color.Name,
                ColourCode = b.Color.Code,
                Type = b.ThermoProduction.Roll.RecipeVersion.RecipeFamilyId,
            })
            .Select(g => new { g.Key, Count = g.Count(), Weight = g.Sum(b => b.Weight) })
            .ToListAsync(cancellationToken);

        return bags
            .Select(b => new Made(
                codes.For(b.Key.ProductId, b.Key.ColorId, b.Key.IsAbsorbent, b.Key.PieceCount, b.Key.ColourCode),
                b.Key.ProductName,
                types.NameOf(b.Key.Type),
                b.Key.ColourName,
                b.Count,
                b.Weight,
                0,
                b.Count * b.Key.PieceCount))
            .ToList();
    }

    private async Task<List<Made>> PalletsAsync(
        DateOnly first,
        DateOnly next,
        MonthlyReportFilter filter,
        RollTypes types,
        ProductCodeBook codes,
        CancellationToken cancellationToken)
    {
        var recipes = types.Of(filter.TypeId);

        // Finished ones: full, or closed not full and put away (section 19.21). One still
        // being filled is not made yet. It belongs to the shift it was started on, as on
        // every other screen.
        var pallets = await db.WoodenPallets
            .Where(p => p.ShiftLine.ShiftReport.ProductionDate >= first
                        && p.ShiftLine.ShiftReport.ProductionDate < next)
            .Where(p => p.CancelledAt == null && (p.CompletedAt != null || p.ClosedAt != null))
            .Where(p => p.ProductId != null && p.ColorId != null)
            .Where(p => filter.ColorId == null || p.ColorId == filter.ColorId)
            .Where(p => filter.TypeId == null
                        || p.Assignments.Any(a => a.ReversedAt == null
                                                  && recipes.Contains(
                                                      a.ProducedBag.ThermoProduction.Roll.RecipeVersion.RecipeFamilyId)))
            .Select(p => new
            {
                ProductId = p.ProductId!.Value,
                ProductName = p.Product!.Name,
                p.Product.IsAbsorbent,
                p.Product.PiecesPerBag,
                ColorId = p.ColorId!.Value,
                ColourName = p.Color!.Name,
                ColourCode = p.Color.Code,
                // Every bag it was finished with, the ones since sent out on their own too
                // (section 19.47): sending a bag out does not unmake it.
                Weight = p.Assignments.Where(a => a.ReversedAt == null).Sum(a => (decimal?)a.ProducedBag.Weight) ?? 0m,
                Type = p.Assignments
                    .Where(a => a.ReversedAt == null)
                    .Select(a => (int?)a.ProducedBag.ThermoProduction.Roll.RecipeVersion.RecipeFamilyId)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return pallets
            .Select(p => new Made(
                PalletCode.General(
                    codes.For(p.ProductId, p.ColorId, p.IsAbsorbent, p.PiecesPerBag, p.ColourCode)),
                p.ProductName,
                p.Type is { } type ? types.NameOf(type) : "—",
                p.ColourName,
                1,
                p.Weight,
                0))
            .ToList();
    }

    /// <summary>One row a code. Things with no code are kept apart by what they are.</summary>
    private static MonthlyReportSectionDto Section(MonthlyKind kind, List<Made> made)
    {
        static string Names(IEnumerable<string> names) => string.Join(", ", names.Distinct().Order());

        var rows = made
            .GroupBy(m => m.Code is null ? (null, m.TypeName, m.ColorName) : (m.Code, string.Empty, string.Empty))
            .Select(g => new MonthlyReportRowDto(
                g.Key.Item1,
                kind == MonthlyKind.Roll ? null : Names(g.Select(m => m.ProductName ?? "—")),
                Names(g.Select(m => m.TypeName)),
                Names(g.Select(m => m.ColorName)),
                g.Sum(m => m.Count),
                g.Sum(m => m.Weight),
                g.Sum(m => m.Unweighed),
                kind == MonthlyKind.Bag ? g.Sum(m => m.Plates ?? 0) : null))
            .OrderBy(r => r.Code is null)
            .ThenBy(r => r.Code, StringComparer.Ordinal)
            .ThenBy(r => r.TypeName, StringComparer.Ordinal)
            .ToList();

        return new MonthlyReportSectionDto(
            kind, rows, rows.Sum(r => r.Count), rows.Sum(r => r.Weight), rows.Sum(r => r.Unweighed),
            kind == MonthlyKind.Bag ? rows.Sum(r => r.Plates ?? 0) : null);
    }
}
