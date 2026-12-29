using System.Globalization;
using Colors.Application.Features.Inventory;
using Colors.Infrastructure.Services.MasterData;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Inventory;

/// <summary>
/// The totals of the rolls, bags and pallets, and what they can be filtered by
/// (specification section 19.78).
///
/// Added up by the database. A year of bags is well over a hundred thousand rows, and the
/// screen asks again each time a filter changes.
/// </summary>
public partial class ProducedStockService
{
    /// <summary>
    /// What is known of one roll, bag or pallet that a total can be split by. Every query
    /// below names every one of these, and says 0 for what the kind does not have. One left out
    /// cannot be turned into SQL, and PostgreSQL refuses to add up a bare null; either way the
    /// total would fail when somebody asks for it, not when it is built.
    /// </summary>
    private sealed class Fact
    {
        public int? TypeId { get; init; }

        public string? TypeName { get; init; }

        public int? ColorId { get; init; }

        public string? ColorName { get; init; }

        public int ShiftId { get; init; }

        public string? ShiftName { get; init; }

        public DateOnly Day { get; init; }

        public decimal? Weight { get; init; }

        public decimal? Length { get; init; }

        public int Pieces { get; init; }
    }

    /// <summary>A fact with only the group it falls in.</summary>
    private sealed class Placed
    {
        public int? GroupId { get; init; }

        public string? GroupName { get; init; }

        public decimal? Weight { get; init; }

        public decimal? Length { get; init; }

        public int Pieces { get; init; }
    }

    private sealed record Group(int? Id, string? Name, ProducedTotalsDto Totals);

    private static readonly ProducedTotalsDto Nothing = new(0, 0m, 0m, 0, 0, 0);

    public async Task<ProducedSummaryDto> GetSummaryAsync(
        ProducedStockFilter filter,
        ProducedGrouping groupBy,
        CancellationToken cancellationToken = default)
    {
        var groups = groupBy == ProducedGrouping.Status
            ? await ByStatusAsync(filter, cancellationToken)
            : (await GroupsAsync(filter, groupBy, cancellationToken)).Select(g => Named(g, groupBy)).ToList();

        // By date the newest first, by age and status in their own order, and the rest with
        // the most of it first: the question there is what there is most of.
        var ordered = groupBy switch
        {
            ProducedGrouping.Month or ProducedGrouping.Year =>
                groups.OrderByDescending(g => g.Key, StringComparer.Ordinal).ToList(),
            ProducedGrouping.Age =>
                groups.OrderBy(g => StockAge.Find(g.Key)?.FromDays).ToList(),
            ProducedGrouping.Status => groups,
            _ => groups.OrderByDescending(g => g.Totals.Count).ThenBy(g => g.Name, StringComparer.Ordinal).ToList(),
        };

        return new ProducedSummaryDto(groups.Aggregate(Nothing, (sum, g) => Plus(sum, g.Totals)), ordered);
    }

    public async Task<ProducedChoicesDto> GetChoicesAsync(string kind, CancellationToken cancellationToken = default)
    {
        var facts = await FactsAsync(new ProducedStockFilter(kind), cancellationToken);
        var types = await facts.Where(f => f.TypeId != null)
            .Select(f => new { Id = f.TypeId!.Value, f.TypeName }).Distinct().ToListAsync(cancellationToken);
        var colours = await facts.Where(f => f.ColorId != null)
            .Select(f => new { Id = f.ColorId!.Value, f.ColorName }).Distinct().ToListAsync(cancellationToken);
        var shifts = await facts
            .Select(f => new { f.ShiftId, f.ShiftName }).Distinct().ToListAsync(cancellationToken);
        var first = await facts.MinAsync(f => (DateOnly?)f.Day, cancellationToken);

        static IReadOnlyList<FilterChoiceDto> ByName(IEnumerable<FilterChoiceDto> choices) =>
            choices.OrderBy(c => c.Name, StringComparer.Ordinal).ToList();

        return new ProducedChoicesDto(
            GetStatuses(kind),
            ByName(types.Select(t => new FilterChoiceDto(t.Id, t.TypeName ?? string.Empty))),
            ByName(colours.Select(c => new FilterChoiceDto(c.Id, c.ColorName ?? string.Empty))),
            ByName(shifts.Select(s => new FilterChoiceDto(s.ShiftId, s.ShiftName ?? string.Empty))),
            first?.Year);
    }

    /// <summary>
    /// One total for each status. Asked status by status, with the same filter the list
    /// uses: a pallet's status is worked out from its dates and bags, not stored, and
    /// working it out a second way here is how the two would come to disagree.
    /// </summary>
    private async Task<List<ProducedGroupDto>> ByStatusAsync(
        ProducedStockFilter filter,
        CancellationToken cancellationToken)
    {
        var groups = new List<ProducedGroupDto>();
        foreach (var status in GetStatuses(filter.Kind))
        {
            if (Trimmed(filter.Status) is { } only && !only.Equals(status, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var totals = (await GroupsAsync(filter with { Status = status }, ProducedGrouping.Year, cancellationToken))
                .Aggregate(Nothing, (sum, g) => Plus(sum, g.Totals));
            if (totals.Count > 0)
            {
                groups.Add(new ProducedGroupDto(status, status, totals));
            }
        }

        return groups;
    }

    private async Task<List<Group>> GroupsAsync(
        ProducedStockFilter filter,
        ProducedGrouping groupBy,
        CancellationToken cancellationToken)
    {
        var groups = await AddUpAsync(await FactsAsync(filter, cancellationToken), groupBy, cancellationToken);
        if (!IsKind(filter, "Pallet"))
        {
            return groups;
        }

        // A pallet weighs what stands on it, so the bags on these pallets are added up in the
        // same groups and put beside the pallets.
        var bags = (await AddUpAsync(await BagsOnAsync(filter, cancellationToken), groupBy, cancellationToken))
            .ToDictionary(g => (g.Id, g.Name), g => g.Totals);
        return groups
            .Select(g => bags.TryGetValue((g.Id, g.Name), out var on)
                ? g with { Totals = new ProducedTotalsDto(g.Totals.Count, on.Weight, 0m, on.Pieces, on.Count, 0) }
                : g with { Totals = Nothing with { Count = g.Totals.Count } })
            .ToList();
    }

    private async Task<List<Group>> AddUpAsync(
        IQueryable<Fact> facts,
        ProducedGrouping groupBy,
        CancellationToken cancellationToken)
    {
        var rows = await Place(facts, groupBy)
            .GroupBy(p => new { p.GroupId, p.GroupName })
            .Select(g => new
            {
                g.Key.GroupId,
                g.Key.GroupName,
                Count = g.Count(),
                Weighed = g.Count(p => p.Weight != null),
                Weight = g.Sum(p => p.Weight) ?? 0m,
                Length = g.Sum(p => p.Length) ?? 0m,
                Pieces = g.Sum(p => (long)p.Pieces),
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new Group(
                r.GroupId,
                r.GroupName,
                new ProducedTotalsDto(r.Count, r.Weight, r.Length, r.Pieces, 0, r.Count - r.Weighed)))
            .ToList();
    }

    /// <summary>Puts each fact in its group: an id with its name, or a number for a date or an age.</summary>
    private IQueryable<Placed> Place(IQueryable<Fact> facts, ProducedGrouping groupBy)
    {
        // The last day of each age, counted back from the factory's today.
        var today = clock.Today;
        var (day30, day60, day90, day180) =
            (today.AddDays(-StockAge.Steps[0].ToDays!.Value), today.AddDays(-StockAge.Steps[1].ToDays!.Value),
             today.AddDays(-StockAge.Steps[2].ToDays!.Value), today.AddDays(-StockAge.Steps[3].ToDays!.Value));

        return groupBy switch
        {
            ProducedGrouping.Type => facts.Select(f => new Placed
            {
                GroupId = f.TypeId,
                GroupName = f.TypeName,
                Weight = f.Weight,
                Length = f.Length,
                Pieces = f.Pieces,
            }),
            ProducedGrouping.Colour => facts.Select(f => new Placed
            {
                GroupId = f.ColorId,
                GroupName = f.ColorName,
                Weight = f.Weight,
                Length = f.Length,
                Pieces = f.Pieces,
            }),
            ProducedGrouping.Shift => facts.Select(f => new Placed
            {
                GroupId = f.ShiftId,
                GroupName = f.ShiftName,
                Weight = f.Weight,
                Length = f.Length,
                Pieces = f.Pieces,
            }),
            ProducedGrouping.Month => facts.Select(f => new Placed
            {
                GroupId = (f.Day.Year * 100) + f.Day.Month,
                GroupName = null,
                Weight = f.Weight,
                Length = f.Length,
                Pieces = f.Pieces,
            }),
            ProducedGrouping.Age => facts.Select(f => new Placed
            {
                GroupId = f.Day >= day30 ? 0 : f.Day >= day60 ? 1 : f.Day >= day90 ? 2 : f.Day >= day180 ? 3 : 4,
                GroupName = null,
                Weight = f.Weight,
                Length = f.Length,
                Pieces = f.Pieces,
            }),
            _ => facts.Select(f => new Placed
            {
                GroupId = f.Day.Year,
                GroupName = null,
                Weight = f.Weight,
                Length = f.Length,
                Pieces = f.Pieces,
            }),
        };
    }

    private static ProducedGroupDto Named(Group group, ProducedGrouping groupBy)
    {
        var id = group.Id;
        var (key, name) = groupBy switch
        {
            ProducedGrouping.Month when id is not null => Same($"{id / 100:0000}-{id % 100:00}"),
            ProducedGrouping.Age when id is not null => Same(StockAge.Steps[id.Value].Key),
            ProducedGrouping.Year when id is not null => Same(id.Value.ToString(CultureInfo.InvariantCulture)),
            _ => (id?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, group.Name ?? string.Empty),
        };
        return new ProducedGroupDto(key, name, group.Totals);

        static (string, string) Same(string text) => (text, text);
    }

    private async Task<IQueryable<Fact>> FactsAsync(ProducedStockFilter filter, CancellationToken cancellationToken)
    {
        if (IsKind(filter, "Pallet"))
        {
            return (await PalletsMatchingAsync(filter, cancellationToken)).Select(p => new Fact
            {
                TypeId = p.ProductId,
                TypeName = p.Product != null ? p.Product.Name : null,
                ColorId = p.ColorId,
                ColorName = p.Color != null ? p.Color.Name : null,
                ShiftId = p.ShiftLine.ShiftReport.ShiftId,
                ShiftName = p.ShiftLine.ShiftReport.Shift.Name,
                Day = p.ShiftLine.ShiftReport.ProductionDate,
                Weight = 0m,
                Length = 0m,
                Pieces = 0,
            });
        }

        if (IsKind(filter, "Bag"))
        {
            var codes = await ProductCodeBook.LoadAsync(db, cancellationToken);
            return (await db.MatchingBagsAsync(filter, clock.Today, codes, cancellationToken)).Select(b => new Fact
            {
                TypeId = b.ProductId,
                TypeName = b.Product.Name,
                ColorId = b.ColorId,
                ColorName = b.Color.Name,
                ShiftId = b.ThermoProduction.ShiftLine.ShiftReport.ShiftId,
                ShiftName = b.ThermoProduction.ShiftLine.ShiftReport.Shift.Name,
                Day = b.ThermoProduction.ShiftLine.ShiftReport.ProductionDate,
                Weight = b.Weight,
                Length = 0m,
                Pieces = b.PieceCount,
            });
        }

        return db.MatchingRolls(filter, clock.Today).Select(r => new Fact
        {
            TypeId = r.RecipeVersion.RecipeFamilyId,
            TypeName = r.RecipeVersion.Family.Name,
            ColorId = r.ColorId,
            ColorName = r.Color.Name,
            ShiftId = r.Batch.ShiftLine.ShiftReport.ShiftId,
            ShiftName = r.Batch.ShiftLine.ShiftReport.Shift.Name,
            Day = r.ProductionDate,
            Weight = r.Weight,
            Length = r.Length,
            Pieces = 0,
        });
    }

    /// <summary>The bags standing on the pallets that match, each in its pallet's groups.</summary>
    private async Task<IQueryable<Fact>> BagsOnAsync(ProducedStockFilter filter, CancellationToken cancellationToken) =>
        // The same bags the pallet's row counts: on it now, not sent out on their own (19.47).
        from pallet in await PalletsMatchingAsync(filter, cancellationToken)
        join assignment in db.BagPalletAssignments.Where(a => a.ReversedAt == null && a.PalletDispatchId == null)
            on pallet.Id equals assignment.WoodenPalletId
        join bag in db.ProducedBags on assignment.ProducedBagId equals bag.Id
        select new Fact
        {
            TypeId = pallet.ProductId,
            TypeName = pallet.Product != null ? pallet.Product.Name : null,
            ColorId = pallet.ColorId,
            ColorName = pallet.Color != null ? pallet.Color.Name : null,
            ShiftId = pallet.ShiftLine.ShiftReport.ShiftId,
            ShiftName = pallet.ShiftLine.ShiftReport.Shift.Name,
            Day = pallet.ShiftLine.ShiftReport.ProductionDate,
            Weight = bag.Weight,
            Length = 0m,
            Pieces = bag.PieceCount,
        };

    private async Task<IQueryable<Domain.Entities.Packaging.WoodenPallet>> PalletsMatchingAsync(
        ProducedStockFilter filter,
        CancellationToken cancellationToken) =>
        await db.MatchingPalletsAsync(
            filter, clock.Today, await ProductCodeBook.LoadAsync(db, cancellationToken), cancellationToken);

    private static bool IsKind(ProducedStockFilter filter, string kind) =>
        string.Equals(filter.Kind?.Trim(), kind, StringComparison.OrdinalIgnoreCase);

    private static ProducedTotalsDto Plus(ProducedTotalsDto a, ProducedTotalsDto b) => new(
        a.Count + b.Count,
        a.Weight + b.Weight,
        a.Length + b.Length,
        a.Pieces + b.Pieces,
        a.Bags + b.Bags,
        a.Unweighed + b.Unweighed);
}
