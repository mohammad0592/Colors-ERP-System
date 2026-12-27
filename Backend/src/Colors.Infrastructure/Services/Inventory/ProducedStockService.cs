using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Domain.Common;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.MasterData;
using Colors.Infrastructure.Services.Pallets;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Inventory;

/// <summary>
/// Produced stock — rolls, bags and pallets in one list (specification sections 8 to 10).
///
/// Three tables, one answer. The storekeeper holding a label does not know or care which
/// of the three he has, and the barcode table already treats them the same way, so this
/// reads all three and puts them in one shape.
///
/// Each kind keeps its own status words rather than being flattened into a shared set.
/// A roll that <c>Needs test</c> and a bag that is <c>Assigned</c> are genuinely
/// different situations, and blurring them into "in use" would lose what the man needs
/// to know.
/// </summary>
public class ProducedStockService(ColorsDbContext db) : IProducedStockService
{
    // Labels asked for in one go, printed from the print queue — never a screen's list.
    private const int MaxLabels = 500;

    // The three kinds in one list, ordered by when each was made and, at the same moment,
    // by kind and then id. A roll, a bag and a pallet can share an id — they are different
    // tables — so the kind is part of the order and of the cursor.
    private const int RollRank = 0;
    private const int BagRank = 1;
    private const int PalletRank = 2;

    /// <summary>Where the previous page ended: the made time, kind and id of its last row.</summary>
    private sealed record Position(DateTimeOffset At, int Rank, int Id);

    public async Task<Page<ProducedStockItemDto>> GetAsync(
        string? kind = null,
        string? status = null,
        string? search = null,
        bool availableOnly = false,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();
        var wanted = Trimmed(kind);
        var wantedStatus = Trimmed(status);
        var pattern = SearchPattern.Contains(search);
        var term = Trimmed(search);

        var after = Cursor.Decode(page.After, 3);
        var from = after is null ? null : new Position(Cursor.Moment(after[0]), (int)after[1], (int)after[2]);

        // Each kind reads one more than a page after the cursor — the most any of them can
        // put on this page — and the three are merged. So a page costs at most three small
        // reads, never the whole of any table.
        var take = page.Take + 1;
        var rows = new List<(ProducedStockItemDto Item, int Rank)>();
        var total = 0;

        if (Wants(wanted, "Roll"))
        {
            var (items, count) = await RollsAsync(wantedStatus, pattern, availableOnly, from, take, cancellationToken);
            rows.AddRange(items.Select(i => (i, RollRank)));
            total += count;
        }

        if (Wants(wanted, "Bag"))
        {
            var (items, count) = await BagsAsync(wantedStatus, pattern, term, availableOnly, from, take, cancellationToken);
            rows.AddRange(items.Select(i => (i, BagRank)));
            total += count;
        }

        if (Wants(wanted, "Pallet"))
        {
            var (items, count) = await PalletsAsync(wantedStatus, pattern, term, availableOnly, from, take, cancellationToken);
            rows.AddRange(items.Select(i => (i, PalletRank)));
            total += count;
        }

        var ordered = rows
            .OrderByDescending(r => r.Item.CreatedAt)
            .ThenByDescending(r => r.Rank)
            .ThenByDescending(r => r.Item.Id)
            .Take(take)
            .ToList();

        string? next = null;
        if (ordered.Count > page.Take)
        {
            ordered.RemoveAt(ordered.Count - 1);
            var last = ordered[^1];
            next = Cursor.Encode(Cursor.Of(last.Item.CreatedAt), last.Rank, last.Item.Id);
        }

        return new Page<ProducedStockItemDto>(ordered.Select(r => r.Item).ToList(), next, total);
    }

    public IReadOnlyList<string> GetStatuses(string? kind = null)
    {
        // Every status each kind can be in, for the screen's filter. Not read off the rows a
        // screen has loaded: those are one page, and a status further back would be missing.
        var wanted = Trimmed(kind);
        var names = new List<string>();
        if (Wants(wanted, "Roll"))
        {
            names.AddRange(Enum.GetNames<RollStatus>());
        }

        if (Wants(wanted, "Bag"))
        {
            names.AddRange(Enum.GetNames<ProducedBagStatus>());
        }

        if (Wants(wanted, "Pallet"))
        {
            names.AddRange(Enum.GetNames<PalletStatus>());
        }

        return names.Select(Spaced).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    public async Task<Result<BarcodeLabelDto>> GetLabelAsync(
        string barcode,
        CancellationToken cancellationToken = default)
    {
        // Cleaned as every lookup cleans: capitals, no spaces (specification section 19.12).
        var value = Trimmed(barcode) is { } typed ? RollCode.AsBarcode(typed) : null;
        if (value is null)
        {
            return Result<BarcodeLabelDto>.Failure(
                ErrorCode.ValidationFailed, "Which label?", "stock.whichLabel");
        }

        var found = await db.Barcodes
            .FirstOrDefaultAsync(b => b.Value == value, cancellationToken);

        if (found is null)
        {
            return Result<BarcodeLabelDto>.Failure(
                ErrorCode.NotFound, $"No label in the system matches {value}.", "stock.noMatch", value);
        }

        return found.ObjectType switch
        {
            BarcodeObjectType.Roll => await RollLabelAsync(found.Value, found.ObjectId, cancellationToken),
            BarcodeObjectType.Bag => await BagLabelAsync(found.Value, found.ObjectId, cancellationToken),
            BarcodeObjectType.Pallet => await PalletLabelAsync(found.Value, found.ObjectId, cancellationToken),
            BarcodeObjectType.Container => await ContainerLabelAsync(found.Value, found.ObjectId, cancellationToken),
            _ => Result<BarcodeLabelDto>.Failure(
                ErrorCode.NotFound, "Nothing is known about that label.", "stock.unknownLabel"),
        };
    }

    public async Task<IReadOnlyList<BarcodeLabelDto>> GetLabelsAsync(
        IReadOnlyList<string> barcodes,
        CancellationToken cancellationToken = default)
    {
        var labels = new List<BarcodeLabelDto>();

        foreach (var barcode in barcodes.Take(MaxLabels))
        {
            var label = await GetLabelAsync(barcode, cancellationToken);

            // One code nobody can resolve must not stop the other thirteen printing.
            if (label.IsSuccess && label.Value is not null)
            {
                labels.Add(label.Value);
            }
        }

        return labels;
    }

    // ---------- the three kinds ----------
    //
    // Each filters in SQL — status, still in stock, the search box — counts what matches,
    // and reads the rows after the cursor, newest first. The status a person picks is the
    // spaced word the list shows ("Needs test"); a word that is not one of this kind's
    // statuses matches none of this kind, which is right: "Assigned" is a bag's, not a roll's.

    private async Task<(List<ProducedStockItemDto> Items, int Total)> RollsAsync(
        string? status,
        string? pattern,
        bool availableOnly,
        Position? from,
        int take,
        CancellationToken cancellationToken)
    {
        var rolls = db.Rolls.AsQueryable();

        if (status is not null)
        {
            rolls = Enum.TryParse<RollStatus>(Unspaced(status), ignoreCase: true, out var wanted)
                ? rolls.Where(r => r.Status == wanted)
                : rolls.Where(r => false);
        }

        if (availableOnly)
        {
            // A roll taken out of the thermo unfinished is back in stock (section 19.23).
            rolls = rolls.Where(r => r.Status == RollStatus.Available || r.Status == RollStatus.NotCompleted);
        }

        if (pattern is not null)
        {
            // The label, the code written on the roll, what it is, or its colour.
            rolls = rolls.Where(r =>
                EF.Functions.ILike(r.RollCode, pattern)
                || EF.Functions.ILike(r.RecipeVersion.Family.Name, pattern)
                || EF.Functions.ILike(r.Color.Name, pattern)
                || db.Barcodes.Any(b => b.ObjectType == BarcodeObjectType.Roll && b.ObjectId == r.Id
                                        && b.IsActive && EF.Functions.ILike(b.Value, pattern)));
        }

        var total = await rolls.CountAsync(cancellationToken);

        if (from is not null)
        {
            var at = from.At;
            var id = from.Id;
            rolls = RollRank < from.Rank ? rolls.Where(r => r.ProducedAt <= at)
                : RollRank > from.Rank ? rolls.Where(r => r.ProducedAt < at)
                : rolls.Where(r => r.ProducedAt < at || (r.ProducedAt == at && r.Id < id));
        }

        var page = await rolls
            .Include(r => r.Batch).ThenInclude(b => b.ShiftLine)
                .ThenInclude(l => l.ShiftReport).ThenInclude(s => s.Shift)
            .Include(r => r.Color)
            .Include(r => r.RecipeVersion).ThenInclude(v => v.Family)
            .Include(r => r.TestReport)
            .OrderByDescending(r => r.ProducedAt)
            .ThenByDescending(r => r.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        var codes = await CodesAsync(BarcodeObjectType.Roll, page.Select(r => r.Id), cancellationToken);

        var items = page
            .Select(r => new ProducedStockItemDto(
                "Roll",
                r.Id,
                codes.GetValueOrDefault(r.Id, string.Empty),
                r.RollCode,
                $"{r.RecipeVersion.Family.Name} · {r.Color.Name}",
                Spaced(r.Status.ToString()),
                // A roll taken out of the thermo unfinished is back in stock (section 19.23).
                r.Status is RollStatus.Available or RollStatus.NotCompleted,
                // The shift, not the batch. Nobody opens a mix any more, so its number
                // is not a thing anybody in the factory knows (specification section 8).
                $"Shift {r.Batch.ShiftLine.ShiftReport.Shift.Name}",
                r.Weight,
                r.Length,
                null,
                r.ProductionDate,
                r.ProducedAt,
                r.GeneralCode))
            .ToList();

        return (items, total);
    }

    private async Task<(List<ProducedStockItemDto> Items, int Total)> BagsAsync(
        string? status,
        string? pattern,
        string? term,
        bool availableOnly,
        Position? from,
        int take,
        CancellationToken cancellationToken)
    {
        var bags = db.ProducedBags.AsQueryable();
        var productCodes = await ProductCodeBook.LoadAsync(db, cancellationToken);

        if (status is not null)
        {
            bags = Enum.TryParse<ProducedBagStatus>(Unspaced(status), ignoreCase: true, out var wanted)
                ? bags.Where(b => b.Status == wanted)
                : bags.Where(b => false);
        }

        if (availableOnly)
        {
            bags = bags.Where(b => b.Status == ProducedBagStatus.Available);
        }

        if (pattern is not null && term is not null)
        {
            // A bag's product code is worked out, not stored, so the products and colours
            // whose code matches are found first — a few dozen pairs — and the bags of those.
            var codeKeys = await CodeKeysMatchingAsync(productCodes, term, cancellationToken);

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

        var total = await bags.CountAsync(cancellationToken);

        if (from is not null)
        {
            var at = from.At;
            var id = from.Id;
            bags = BagRank < from.Rank ? bags.Where(b => b.CreatedAt <= at)
                : BagRank > from.Rank ? bags.Where(b => b.CreatedAt < at)
                : bags.Where(b => b.CreatedAt < at || (b.CreatedAt == at && b.Id < id));
        }

        var page = await bags
            .Include(b => b.Color)
            .Include(b => b.Product)
            .Include(b => b.ThermoProduction).ThenInclude(t => t.Roll)
            .Include(b => b.ThermoProduction).ThenInclude(t => t.ShiftLine)
                .ThenInclude(l => l.ShiftReport)
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        var codes = await CodesAsync(BarcodeObjectType.Bag, page.Select(b => b.Id), cancellationToken);

        // Which pallet a bag sits on. Only the live assignments — a bag taken off is
        // back in the store, and saying otherwise is exactly the mistake to avoid.
        var bagIds = page.Select(b => b.Id).ToList();
        var onPallets = await db.BagPalletAssignments
            .Where(a => bagIds.Contains(a.ProducedBagId) && a.ReversedAt == null)
            .Select(a => new { a.ProducedBagId, a.WoodenPalletId, Dispatched = a.PalletDispatchId != null })
            .ToDictionaryAsync(a => a.ProducedBagId, a => (a.WoodenPalletId, a.Dispatched), cancellationToken);
        var palletCodes = await CodesAsync(
            BarcodeObjectType.Pallet, onPallets.Values.Select(v => v.WoodenPalletId), cancellationToken);

        var items = page
            .Select(b => new ProducedStockItemDto(
                "Bag",
                b.Id,
                codes.GetValueOrDefault(b.Id, string.Empty),
                productCodes.For(b.ProductId, b.ColorId, b.Product.IsAbsorbent, b.PieceCount, b.Color.Code),
                $"{b.Product.Name} · {b.Color.Name}",
                Spaced(b.Status.ToString()),
                b.Status == ProducedBagStatus.Available,
                // The roll stays on the row even once the bag is packed. Searching a
                // roll code has to find the bags it made — that is the traceability the
                // bag barcodes exist for, and it would be lost the moment the bag went
                // onto a pallet.
                // The pallet by its code, the name it has everywhere (section 19.42).
                // Sent out on its own still names the pallet it left from (section 19.47).
                onPallets.TryGetValue(b.Id, out var onPallet)
                    ? $"{(onPallet.Dispatched ? "Dispatched from" : "On")} {palletCodes.GetValueOrDefault(onPallet.WoodenPalletId, "a pallet")} · from roll {b.ThermoProduction.Roll.RollCode}"
                    : $"From roll {b.ThermoProduction.Roll.RollCode}",
                b.Weight,
                null,
                b.PieceCount,
                b.ThermoProduction.ShiftLine.ShiftReport.ProductionDate,
                b.CreatedAt))
            .ToList();

        return (items, total);
    }

    private async Task<(List<ProducedStockItemDto> Items, int Total)> PalletsAsync(
        string? status,
        string? pattern,
        string? term,
        bool availableOnly,
        Position? from,
        int take,
        CancellationToken cancellationToken)
    {
        var pallets = db.WoodenPallets.AsQueryable();

        if (status is not null)
        {
            pallets = Enum.TryParse<PalletStatus>(Unspaced(status), ignoreCase: true, out var wanted)
                ? pallets.WithStatus(wanted)
                : pallets.Where(p => false);
        }

        if (availableOnly)
        {
            pallets = pallets.BeingBuilt();
        }

        var productCodes = await ProductCodeBook.LoadAsync(db, cancellationToken);

        if (pattern is not null && term is not null)
        {
            // The pallet's own code, its general code (PN500B — worked out, so matched
            // the way a bag's code is), what is on it, or the line that built it.
            var codeKeys = await CodeKeysMatchingAsync(productCodes, term, cancellationToken, prefix: "P");
            pallets = pallets.Where(p =>
                (p.ProductId != null && p.ColorId != null
                    && codeKeys.Contains(((long)p.ProductId.Value * CodeKeyStep) + p.ColorId.Value))
                || (p.Product != null && EF.Functions.ILike(p.Product.Name, pattern))
                || (p.Color != null && EF.Functions.ILike(p.Color.Name, pattern))
                || EF.Functions.ILike(p.ShiftLine.ProductionLine.Name, pattern)
                || db.Barcodes.Any(b => b.ObjectType == BarcodeObjectType.Pallet && b.ObjectId == p.Id
                                        && b.IsActive && EF.Functions.ILike(b.Value, pattern)));
        }

        var total = await pallets.CountAsync(cancellationToken);

        if (from is not null)
        {
            var at = from.At;
            var id = from.Id;
            pallets = PalletRank < from.Rank ? pallets.Where(p => p.CreatedAt <= at)
                : PalletRank > from.Rank ? pallets.Where(p => p.CreatedAt < at)
                : pallets.Where(p => p.CreatedAt < at || (p.CreatedAt == at && p.Id < id));
        }

        var page = await pallets
            .Include(p => p.Color)
            .Include(p => p.Product)
            .Include(p => p.ShiftLine).ThenInclude(l => l.ProductionLine)
            .Include(p => p.ShiftLine).ThenInclude(l => l.ShiftReport)
            .Include(p => p.Assignments).ThenInclude(a => a.ProducedBag)
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id)
            .Take(take)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        var codes = await CodesAsync(BarcodeObjectType.Pallet, page.Select(p => p.Id), cancellationToken);

        var items = page
            .Select(p =>
            {
                // What stands on it now: not the bags sent out on their own (19.47).
                var live = p.Assignments.Where(a => a.IsOnPallet).ToList();

                return new ProducedStockItemDto(
                    "Pallet",
                    p.Id,
                    codes.GetValueOrDefault(p.Id, string.Empty),
                    // Its general code, P and the code of the bags on it (section 19.26) —
                    // never its number, which nobody sees (section 19.42). An empty pallet
                    // has no product yet, so no general code.
                    p.Product is null || p.Color is null
                        ? "Empty"
                        : PalletCode.General(productCodes.For(
                            p.Product.Id, p.Color.Id, p.Product.IsAbsorbent, p.Product.PiecesPerBag, p.Color.Code)),
                    p.Product is null
                        ? "Nothing on it yet"
                        : $"{p.Product.Name} · {p.Color?.Name}",
                    // Spaced like the rolls and bags: "Closed not full", not "ClosedNotFull".
                    Spaced(p.Status.ToString()),
                    p.Status is PalletStatus.Empty or PalletStatus.Opened,
                    $"{live.Count} bag{(live.Count == 1 ? "" : "s")} · {p.ShiftLine.ProductionLine.Name}",
                    live.Sum(a => a.ProducedBag.Weight),
                    null,
                    live.Sum(a => a.ProducedBag.PieceCount),
                    p.ShiftLine.ShiftReport.ProductionDate,
                    p.CreatedAt);
            })
            .ToList();

        return (items, total);
    }

    // A product and a colour as one number, so "bags of these pairs" is one IN list the
    // database can answer. Colour ids stay far below the step.
    private const long CodeKeyStep = 1_000_000;

    /// <summary>
    /// The product and colour pairs whose code contains the search text — a bag's code, or
    /// with <paramref name="prefix"/> "P" a pallet's general code.
    /// </summary>
    private async Task<List<long>> CodeKeysMatchingAsync(
        ProductCodeBook book,
        string term,
        CancellationToken cancellationToken,
        string prefix = "")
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

    // ---------- labels ----------

    private async Task<Result<BarcodeLabelDto>> RollLabelAsync(
        string barcode,
        int rollId,
        CancellationToken cancellationToken)
    {
        var roll = await db.Rolls
            .Include(r => r.Color)
            .Include(r => r.RecipeVersion).ThenInclude(v => v.Family)
            .Include(r => r.TestReport)
            .Include(r => r.Batch).ThenInclude(b => b.ShiftLine).ThenInclude(l => l.ShiftReport)
                .ThenInclude(s => s.Shift)
            .FirstOrDefaultAsync(r => r.Id == rollId, cancellationToken);

        return roll is null
            ? Gone(barcode)
            : Result<BarcodeLabelDto>.Success(new BarcodeLabelDto(
                barcode,
                "Roll",
                roll.RollCode,
                null,
                null,
                // No product on a roll's label: its type is its recipe, printed below
                // (section 19.17), and the product is only named at the thermo.
                null,
                roll.Color.Name,
                null,
                roll.Weight,
                roll.Length,
                roll.Batch.ShiftLine.ShiftReport.Shift.Name,
                roll.ProductionDate,
                roll.ProducedAt,
                null,
                null,
                $"{roll.RecipeVersion.RecipeNumber} — {roll.RecipeVersion.Family.Name}"));
    }

    private async Task<Result<BarcodeLabelDto>> BagLabelAsync(
        string barcode,
        int bagId,
        CancellationToken cancellationToken)
    {
        var bag = await db.ProducedBags
            .Include(b => b.Color)
            .Include(b => b.Product)
            .Include(b => b.ThermoProduction).ThenInclude(t => t.Roll)
            .Include(b => b.ThermoProduction).ThenInclude(t => t.ShiftLine)
                .ThenInclude(l => l.ShiftReport).ThenInclude(s => s.Shift)
            .FirstOrDefaultAsync(b => b.Id == bagId, cancellationToken);

        if (bag is null)
        {
            return Gone(barcode);
        }

        var productCode = (await ProductCodeBook.LoadAsync(db, cancellationToken))
            .For(bag.ProductId, bag.ColorId, bag.Product.IsAbsorbent, bag.PieceCount, bag.Color.Code);

        return Result<BarcodeLabelDto>.Success(new BarcodeLabelDto(
            barcode,
            "Bag",
            productCode,
            // The factory already prints the roll number on every bag, and does its
            // traceability on paper with it. Keeping it makes the label familiar.
            bag.ThermoProduction.Roll.RollCode,
            productCode,
            bag.Product.Name,
            bag.Color.Name,
            bag.PieceCount,
            bag.Weight,
            null,
            // The thermo shift, which is not the shift inside the roll code — the two
            // are genuinely different, which is why the run is its own record.
            bag.ThermoProduction.ShiftLine.ShiftReport.Shift.Name,
            bag.ThermoProduction.ShiftLine.ShiftReport.ProductionDate,
            bag.CreatedAt,
            null,
            null,
            ProductArabicName: bag.Product.ArabicName));
    }

    private async Task<Result<BarcodeLabelDto>> PalletLabelAsync(
        string barcode,
        int palletId,
        CancellationToken cancellationToken)
    {
        var pallet = await db.WoodenPallets
            .Include(p => p.Color)
            .Include(p => p.Product)
            .Include(p => p.ShiftLine).ThenInclude(l => l.ShiftReport).ThenInclude(s => s.Shift)
            .Include(p => p.Assignments).ThenInclude(a => a.ProducedBag)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);

        if (pallet is null)
        {
            return Gone(barcode);
        }

        // What stands on it now: not the bags sent out on their own (19.47).
        var live = pallet.Assignments.Where(a => a.IsOnPallet).ToList();

        // P in front of the code of the bags on it — PAB500B, PBB (section 19.26). The
        // pallet took its product and colour off its first bag, so they are the bags'.
        string? generalCode = null;
        if (pallet.Product is not null && pallet.Color is not null)
        {
            var book = await ProductCodeBook.LoadAsync(db, cancellationToken);
            generalCode = PalletCode.General(book.For(
                pallet.Product.Id,
                pallet.Color.Id,
                pallet.Product.IsAbsorbent,
                pallet.Product.PiecesPerBag,
                pallet.Color.Code));
        }

        return Result<BarcodeLabelDto>.Success(new BarcodeLabelDto(
            barcode,
            "Pallet",
            // On top, the general code, as a bag's label has its product code; the
            // pallet's own code is printed over the barcode. A pallet nothing has gone on
            // has no general code yet, so it shows its own.
            generalCode ?? barcode,
            null,
            generalCode,
            pallet.Product?.Name,
            pallet.Color?.Name,
            live.Sum(a => a.ProducedBag.PieceCount),
            live.Sum(a => a.ProducedBag.Weight),
            null,
            pallet.ShiftLine.ShiftReport.Shift.Name,
            pallet.ShiftLine.ShiftReport.ProductionDate,
            // The time in its code: when it was finished, full or closed.
            pallet.CompletedAt ?? pallet.ClosedAt ?? pallet.CreatedAt,
            null,
            null));
    }

    /// <summary>
    /// A container of recycled material (section 19.48): its code, the colour in the
    /// largest letters — what a man choosing a container looks for — what is in it, and
    /// the shift and day it was filled. Drawn when printed, so a container partly issued
    /// and given a new label shows what is left in it.
    /// </summary>
    private async Task<Result<BarcodeLabelDto>> ContainerLabelAsync(
        string barcode,
        int containerId,
        CancellationToken cancellationToken)
    {
        var container = await db.RecycledContainers
            .Include(c => c.Color)
            .Include(c => c.ShiftLine).ThenInclude(l => l!.ShiftReport).ThenInclude(r => r.Shift)
            .Include(c => c.ReturnedFromTicket).ThenInclude(t => t!.ShiftLine).ThenInclude(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == containerId, cancellationToken);

        if (container is null)
        {
            return Gone(barcode);
        }

        // One a stocktake gave its label belongs to no shift (section 19.75): the label then
        // carries its day alone.
        var report = (container.ShiftLine ?? container.ReturnedFromTicket?.ShiftLine)?.ShiftReport;

        return Result<BarcodeLabelDto>.Success(new BarcodeLabelDto(
            barcode,
            "Container",
            barcode,
            null,
            null,
            null,
            container.Color?.Name,
            null,
            container.RemainingWeight > 0 ? container.RemainingWeight : container.Weight,
            null,
            report?.Shift.Name,
            report?.ProductionDate
                ?? ContainerCode.DayOf(barcode)
                ?? DateOnly.FromDateTime(container.RecordedAt.UtcDateTime),
            container.RecordedAt,
            null,
            null));
    }

    // ---------- helpers ----------

    private async Task<Dictionary<int, string>> CodesAsync(
        BarcodeObjectType objectType,
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        return await db.Barcodes
            .Where(b => b.ObjectType == objectType && wanted.Contains(b.ObjectId) && b.IsActive)
            .ToDictionaryAsync(b => b.ObjectId, b => b.Value, cancellationToken);
    }

    private static bool Wants(string? asked, string kind) =>
        asked is null || asked.Equals(kind, StringComparison.OrdinalIgnoreCase);

    /// <summary>"Needs test", as a person picks it, back to <c>NeedsTest</c>.</summary>
    private static string Unspaced(string status) => status.Replace(" ", string.Empty);

    /// <summary>
    /// <c>NeedsTest</c> is how the code spells it. <c>Needs test</c> is how a person
    /// reads it.
    /// </summary>
    private static string Spaced(string status) =>
        string.Concat(status.Select((c, i) =>
            i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));

    private static Result<BarcodeLabelDto> Gone(string barcode) =>
        Result<BarcodeLabelDto>.Failure(
            ErrorCode.NotFound, $"{barcode} names something that is no longer here.", "stock.gone", barcode);

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
