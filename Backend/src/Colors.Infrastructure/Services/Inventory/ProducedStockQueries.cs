using Colors.Application.Features.Inventory;
using Colors.Domain.Entities.Packaging;
using Colors.Domain.Entities.Production;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.MasterData;
using Colors.Infrastructure.Services.Pallets;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Inventory;

/// <summary>
/// The rolls, bags and pallets a filter matches (specification sections 19.41 and 19.78).
///
/// Asked in one place because two things ask it: the list, and the totals above it. Written
/// twice, a filter added to one and not the other would show 40 rolls under a line saying 52.
///
/// The status a person picks is the spaced word the list shows ("Needs test"). A word that
/// is not one of this kind's statuses matches none of this kind, which is right: "Assigned"
/// is a bag's, not a roll's.
/// </summary>
internal static class ProducedStockQueries
{
    public static IQueryable<Roll> MatchingRolls(this ColorsDbContext db, ProducedStockFilter filter, DateOnly today)
    {
        var rolls = db.Rolls.AsQueryable();
        var (from, to) = Days(filter, today);

        if (Status(filter) is { } status)
        {
            rolls = Enum.TryParse<RollStatus>(status, ignoreCase: true, out var wanted)
                ? rolls.Where(r => r.Status == wanted)
                : rolls.Where(r => false);
        }

        if (filter.AvailableOnly)
        {
            // A roll taken out of the thermo unfinished is back in stock (section 19.23).
            rolls = rolls.Where(r => r.Status == RollStatus.Available || r.Status == RollStatus.NotCompleted);
        }

        if (filter.InStoreOnly)
        {
            rolls = rolls.Where(r => r.Status == RollStatus.NeedsTest
                                     || r.Status == RollStatus.Available
                                     || r.Status == RollStatus.NotCompleted);
        }

        if (filter.TypeId is not null)
        {
            rolls = rolls.Where(r => r.RecipeVersion.RecipeFamilyId == filter.TypeId);
        }

        if (filter.ColorId is not null)
        {
            rolls = rolls.Where(r => r.ColorId == filter.ColorId);
        }

        if (filter.ShiftId is not null)
        {
            rolls = rolls.Where(r => r.Batch.ShiftLine.ShiftReport.ShiftId == filter.ShiftId);
        }

        if (from is not null)
        {
            rolls = rolls.Where(r => r.ProductionDate >= from);
        }

        if (to is not null)
        {
            rolls = rolls.Where(r => r.ProductionDate <= to);
        }

        if (SearchPattern.Contains(filter.Search) is { } pattern)
        {
            // The label, the code written on the roll, its general code, what it is, or its
            // colour.
            rolls = rolls.Where(r =>
                EF.Functions.ILike(r.RollCode, pattern)
                || (r.GeneralCode != null && EF.Functions.ILike(r.GeneralCode, pattern))
                || EF.Functions.ILike(r.RecipeVersion.Family.Name, pattern)
                || EF.Functions.ILike(r.Color.Name, pattern)
                || db.Barcodes.Any(b => b.ObjectType == BarcodeObjectType.Roll && b.ObjectId == r.Id
                                        && b.IsActive && EF.Functions.ILike(b.Value, pattern)));
        }

        return rolls;
    }

    public static async Task<IQueryable<ProducedBag>> MatchingBagsAsync(
        this ColorsDbContext db,
        ProducedStockFilter filter,
        DateOnly today,
        ProductCodeBook productCodes,
        CancellationToken cancellationToken)
    {
        var bags = db.ProducedBags.AsQueryable();
        var (from, to) = Days(filter, today);

        if (Status(filter) is { } status)
        {
            bags = Enum.TryParse<ProducedBagStatus>(status, ignoreCase: true, out var wanted)
                ? bags.Where(b => b.Status == wanted)
                : bags.Where(b => false);
        }

        if (filter.AvailableOnly)
        {
            bags = bags.Where(b => b.Status == ProducedBagStatus.Available);
        }

        if (filter.InStoreOnly)
        {
            // Loose, or standing on a pallet that has not left.
            bags = bags.Where(b =>
                b.Status == ProducedBagStatus.Available
                || (b.Status == ProducedBagStatus.Assigned
                    && db.BagPalletAssignments.Any(a =>
                        a.ProducedBagId == b.Id && a.ReversedAt == null && a.PalletDispatchId == null
                        && a.WoodenPallet.ShippedAt == null
                        && a.WoodenPallet.CancelledAt == null
                        && a.WoodenPallet.WrittenOffAt == null)));
        }

        if (filter.TypeId is not null)
        {
            bags = bags.Where(b => b.ProductId == filter.TypeId);
        }

        if (filter.ColorId is not null)
        {
            bags = bags.Where(b => b.ColorId == filter.ColorId);
        }

        // The shift and the day of the run that made it, as its row and its label say.
        if (filter.ShiftId is not null)
        {
            bags = bags.Where(b => b.ThermoProduction.ShiftLine.ShiftReport.ShiftId == filter.ShiftId);
        }

        if (from is not null)
        {
            bags = bags.Where(b => b.ThermoProduction.ShiftLine.ShiftReport.ProductionDate >= from);
        }

        if (to is not null)
        {
            bags = bags.Where(b => b.ThermoProduction.ShiftLine.ShiftReport.ProductionDate <= to);
        }

        if (SearchPattern.Contains(filter.Search) is { } pattern)
        {
            // A bag's product code is worked out, not stored, so the products and colours
            // whose code matches are found first — a few dozen pairs — and the bags of those.
            var codeKeys = await CodeKeysMatchingAsync(db, productCodes, filter.Search!.Trim(), string.Empty, cancellationToken);

            // The label, the product code, what it is, its colour, the roll it came from —
            // the roll stays searchable once the bag is packed, which is the traceability the
            // bag labels exist for — or the code of the pallet it is on.
            bags = bags.Where(b =>
                EF.Functions.ILike(b.Product.Name, pattern)
                || EF.Functions.ILike(b.Color.Name, pattern)
                || EF.Functions.ILike(b.ThermoProduction.Roll.RollCode, pattern)
                || codeKeys.Contains(((long)b.ProductId * CodeKeyStep) + b.ColorId)
                || db.BagPalletAssignments.Any(a => a.ProducedBagId == b.Id && a.ReversedAt == null
                                                    && db.Barcodes.Any(c => c.ObjectType == BarcodeObjectType.Pallet
                                                                            && c.ObjectId == a.WoodenPalletId
                                                                            && c.IsActive
                                                                            && EF.Functions.ILike(c.Value, pattern)))
                || db.Barcodes.Any(c => c.ObjectType == BarcodeObjectType.Bag && c.ObjectId == b.Id
                                        && c.IsActive && EF.Functions.ILike(c.Value, pattern)));
        }

        return bags;
    }

    public static async Task<IQueryable<WoodenPallet>> MatchingPalletsAsync(
        this ColorsDbContext db,
        ProducedStockFilter filter,
        DateOnly today,
        ProductCodeBook productCodes,
        CancellationToken cancellationToken)
    {
        var pallets = db.WoodenPallets.AsQueryable();
        var (from, to) = Days(filter, today);

        if (Status(filter) is { } status)
        {
            pallets = Enum.TryParse<PalletStatus>(status, ignoreCase: true, out var wanted)
                ? pallets.WithStatus(wanted)
                : pallets.Where(p => false);
        }

        if (filter.AvailableOnly)
        {
            pallets = pallets.BeingBuilt();
        }

        if (filter.InStoreOnly)
        {
            pallets = pallets.Where(p => p.ShippedAt == null && p.CancelledAt == null && p.WrittenOffAt == null);
        }

        if (filter.TypeId is not null)
        {
            pallets = pallets.Where(p => p.ProductId == filter.TypeId);
        }

        if (filter.ColorId is not null)
        {
            pallets = pallets.Where(p => p.ColorId == filter.ColorId);
        }

        if (filter.ShiftId is not null)
        {
            pallets = pallets.Where(p => p.ShiftLine.ShiftReport.ShiftId == filter.ShiftId);
        }

        if (from is not null)
        {
            pallets = pallets.Where(p => p.ShiftLine.ShiftReport.ProductionDate >= from);
        }

        if (to is not null)
        {
            pallets = pallets.Where(p => p.ShiftLine.ShiftReport.ProductionDate <= to);
        }

        if (SearchPattern.Contains(filter.Search) is { } pattern)
        {
            // The pallet's own code, its general code (PN500B — worked out, so matched
            // the way a bag's code is), what is on it, or the line that built it.
            var codeKeys = await CodeKeysMatchingAsync(db, productCodes, filter.Search!.Trim(), "P", cancellationToken);
            pallets = pallets.Where(p =>
                (p.ProductId != null && p.ColorId != null
                    && codeKeys.Contains(((long)p.ProductId.Value * CodeKeyStep) + p.ColorId.Value))
                || (p.Product != null && EF.Functions.ILike(p.Product.Name, pattern))
                || (p.Color != null && EF.Functions.ILike(p.Color.Name, pattern))
                || EF.Functions.ILike(p.ShiftLine.ProductionLine.Name, pattern)
                || db.Barcodes.Any(b => b.ObjectType == BarcodeObjectType.Pallet && b.ObjectId == p.Id
                                        && b.IsActive && EF.Functions.ILike(b.Value, pattern)));
        }

        return pallets;
    }

    /// <summary>
    /// The production days asked for: the period, narrowed by the age. Both can be set —
    /// "made in November, and over 30 days old" — so the tighter of the two holds at each end.
    /// </summary>
    private static (DateOnly? From, DateOnly? To) Days(ProducedStockFilter filter, DateOnly today)
    {
        var (from, to) = (filter.From, filter.To);

        if (StockAge.Find(filter.Age) is { } age)
        {
            var newest = today.AddDays(-age.FromDays);
            // The youngest step has no newest day: a night shift's day can be ahead of the
            // clock, and what it made is not older than nothing.
            if (age.FromDays > 0 && (to is null || newest < to))
            {
                to = newest;
            }

            if (age.ToDays is not null && today.AddDays(-age.ToDays.Value) is var oldest && (from is null || oldest > from))
            {
                from = oldest;
            }
        }

        return (from, to);
    }

    /// <summary>"Needs test", as a person picks it, back to <c>NeedsTest</c>.</summary>
    private static string? Status(ProducedStockFilter filter) =>
        string.IsNullOrWhiteSpace(filter.Status) ? null : filter.Status.Trim().Replace(" ", string.Empty);

    // A product and a colour as one number, so "bags of these pairs" is one IN list the
    // database can answer. Colour ids stay far below the step.
    private const long CodeKeyStep = 1_000_000;

    /// <summary>
    /// The product and colour pairs whose code contains the search text — a bag's code, or
    /// with <paramref name="prefix"/> "P" a pallet's general code.
    /// </summary>
    private static async Task<List<long>> CodeKeysMatchingAsync(
        ColorsDbContext db,
        ProductCodeBook book,
        string term,
        string prefix,
        CancellationToken cancellationToken)
    {
        var products = await db.Products
            .AsNoTracking()
            .Select(p => new { p.Id, p.IsAbsorbent, p.PiecesPerBag })
            .ToListAsync(cancellationToken);
        var colours = await db.Colors
            .AsNoTracking()
            .Select(c => new { c.Id, c.Code })
            .ToListAsync(cancellationToken);

        return products
            .SelectMany(p => colours.Select(c => new
            {
                Key = (p.Id * CodeKeyStep) + c.Id,
                Code = prefix + book.For(p.Id, c.Id, p.IsAbsorbent, p.PiecesPerBag, c.Code),
            }))
            .Where(x => x.Code.Contains(term, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Key)
            .ToList();
    }
}
