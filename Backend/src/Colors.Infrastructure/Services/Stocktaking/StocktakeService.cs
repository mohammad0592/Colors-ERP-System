using System.Globalization;
using Colors.Application.Common.Models;
using Colors.Application.Features.Stocktaking;
using Colors.Domain.Common;
using Colors.Domain.Constants;
using Colors.Domain.Entities.Packaging;
using Colors.Domain.Entities.Production;
using Colors.Domain.Entities.Stocktaking;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.Recycler;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Colors.Infrastructure.Services.Stocktaking;

/// <summary>
/// Counting the warehouse's rolls, bags and pallets (specification section 19.66).
///
/// Three steps, and only the last changes anything. The warehouse is scanned into an open
/// count; the review compares what was scanned with what the system says is in the
/// warehouse; and the differences are applied at once, less any the administrator leaves
/// out — a corner nobody counted is not written off by mistake.
///
/// What the system says is in the warehouse: rolls that need their test, are available or
/// came out of the thermo unfinished; bags loose or on a pallet still in the factory; and
/// pallets not shipped, cancelled or written off. A pallet scanned is there with the bags
/// recorded on it, unless its bags were counted one by one — the recount — when those
/// bags are what is on it.
///
/// Containers of recycled material are counted with them (section 19.75), each with the
/// weight the system has for it or the one it was found to weigh. They are a material's stock
/// as well as things with labels, so applying also moves the ledger, and once applied the
/// store's figure for each recycled material is what the containers counted hold.
///
/// Which of the three it counts — rolls, bags and pallets, recycle — is chosen when it is
/// opened (section 19.76). What was not chosen is refused at the scanner and is not in the
/// plan at all, so nothing here can change it.
/// </summary>
public class StocktakeService(
    ColorsDbContext db,
    StockLedger ledger,
    TimeProvider timeProvider,
    ILogger<StocktakeService> logger) : IStocktakeService
{
    private const int RecentScans = 25;

    private static readonly RollStatus[] RollsInStock =
        [RollStatus.NeedsTest, RollStatus.Available, RollStatus.NotCompleted];

    // ---------- reading ----------

    public async Task<IReadOnlyList<StocktakeSummaryDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var counts = await db.Stocktakes
            .OrderByDescending(s => s.Number)
            .Select(s => new { Stocktake = s, Scans = s.Scans.Count })
            .ToListAsync(cancellationToken);

        var names = await UserNamesAsync(
            counts.SelectMany(c => new[] { c.Stocktake.OpenedByUserId, c.Stocktake.AppliedByUserId ?? 0 }),
            cancellationToken);

        return counts
            .Select(c => new StocktakeSummaryDto(
                c.Stocktake.Id,
                c.Stocktake.Number,
                c.Stocktake.Status.ToString(),
                names.GetValueOrDefault(c.Stocktake.OpenedByUserId, "—"),
                c.Stocktake.OpenedAt,
                c.Stocktake.AppliedByUserId is { } by ? names.GetValueOrDefault(by, "—") : null,
                c.Stocktake.AppliedAt,
                c.Scans,
                c.Stocktake.CountsRolls,
                c.Stocktake.CountsBagsAndPallets,
                c.Stocktake.CountsRecycle))
            .ToList();
    }

    public async Task<Result<StocktakeDto>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var stocktake = await db.Stocktakes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        return stocktake is null
            ? NotFound<StocktakeDto>()
            : Result<StocktakeDto>.Success(await ToDtoAsync(stocktake, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<StocktakeScanDto>>> GetScansAsync(
        int id, CancellationToken cancellationToken = default)
    {
        var stocktake = await db.Stocktakes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (stocktake is null)
        {
            return NotFound<IReadOnlyList<StocktakeScanDto>>();
        }

        var scans = await db.StocktakeScans.AsNoTracking()
            .Where(s => s.StocktakeId == id)
            .OrderBy(s => s.Id)
            .ToListAsync(cancellationToken);
        var counted = await ScanDtosAsync(scans, cancellationToken);

        // Once closed, the status and weight the system has are today's, not the day's it was
        // counted: a roll formed since would read as though it had been counted formed.
        return Result<IReadOnlyList<StocktakeScanDto>>.Success(
            stocktake.Status == StocktakeStatus.Counting
                ? counted
                : counted
                    .Select(s => s with { State = null, SystemWeight = null, Description = Words(s.Product, s.Colour) })
                    .ToList());
    }

    // ---------- counting ----------

    public async Task<Result<StocktakeDto>> StartAsync(
        StartStocktakeRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (request is { Rolls: false, BagsAndPallets: false, Recycle: false })
        {
            return Invalid<StocktakeDto>("Choose what to count.", "stocktake.nothingChosen");
        }

        // Between shifts (section 19.66): while a shift runs, rolls come off the extruder and
        // bags onto pallets under the counter's feet, and the count is wrong before it ends.
        if (await db.ShiftReports.AnyAsync(r => r.Status == ShiftReportStatus.Open, cancellationToken))
        {
            return Invalid<StocktakeDto>(
                "A shift is open. Count the warehouse between shifts, once it has closed.",
                "stocktake.shiftOpen");
        }

        if (await db.Stocktakes.AnyAsync(s => s.Status == StocktakeStatus.Counting, cancellationToken))
        {
            return Invalid<StocktakeDto>(
                "A stocktake is already being counted. Finish or cancel it first.",
                "stocktake.alreadyCounting");
        }

        var number = (await db.Stocktakes.MaxAsync(s => (int?)s.Number, cancellationToken) ?? 0) + 1;
        var stocktake = new Stocktake
        {
            Number = number,
            Status = StocktakeStatus.Counting,
            CountsRolls = request.Rolls,
            CountsBagsAndPallets = request.BagsAndPallets,
            CountsRecycle = request.Recycle,
            OpenedByUserId = userId,
            OpenedAt = timeProvider.GetUtcNow(),
        };

        db.Stocktakes.Add(stocktake);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Stocktake {Number} opened by user {UserId}", number, userId);
        return Result<StocktakeDto>.Success(await ToDtoAsync(stocktake, cancellationToken));
    }

    public async Task<Result<StocktakeScanDto>> ScanAsync(
        int id,
        StocktakeScanRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var counting = await CountingAsync(id, cancellationToken);
        if (!counting.IsSuccess)
        {
            return Refused<StocktakeScanDto>(counting);
        }

        var value = RollCode.AsBarcode(request.Value ?? string.Empty);
        if (value.Length == 0)
        {
            return Invalid<StocktakeScanDto>("Scan a label, or type its code.", "stocktake.scanEmpty");
        }

        var label = await LabelAsync(value, cancellationToken);
        if (NotCounted<StocktakeScanDto>(counting.Value!, label?.ObjectType) is { } notCounted)
        {
            return notCounted;
        }

        // A container with nothing in it in the store may be at the extruder, or have a new label
        // (section 19.82). Counted under this one, its material would be in the store twice.
        if (label is { ObjectType: BarcodeObjectType.Container }
            && await db.RecycledContainers.AnyAsync(
                c => c.Id == label.ObjectId && c.RemainingWeight <= 0, cancellationToken))
        {
            var trail = await ContainerTrail.ReadAsync(db, [label.ObjectId], cancellationToken);
            if (trail.GetValueOrDefault(label.ObjectId, Whereabouts.Nowhere).WhyNotHere(value) is { } elsewhere)
            {
                return Result<StocktakeScanDto>.Failure(
                    ErrorCode.ValidationFailed, elsewhere.Message, elsewhere.Code, elsewhere.Args);
            }
        }

        // Counted onto a pallet being recounted: only a bag goes on a pallet.
        int? recountOf = null;
        if (request.RecountPalletId is { } palletId)
        {
            var recounting = await db.StocktakeScans.AnyAsync(
                s => s.StocktakeId == id && s.ObjectType == BarcodeObjectType.Pallet
                     && s.ObjectId == palletId && s.IsRecount,
                cancellationToken);
            if (!recounting)
            {
                return Invalid<StocktakeScanDto>("That pallet is not being recounted.", "stocktake.notRecounting");
            }

            if (label?.ObjectType != BarcodeObjectType.Bag)
            {
                return Invalid<StocktakeScanDto>(
                    "Only bags are counted onto a pallet. Finish the recount to scan anything else.",
                    "stocktake.onlyBagsOnPallet");
            }

            recountOf = palletId;
        }

        // Scanned before: the same label, counted once. Scanned again into a recount, it
        // moves onto that pallet — the later scan is where it was found.
        var scan = await db.StocktakeScans.FirstOrDefaultAsync(
            s => s.StocktakeId == id && s.Value == value, cancellationToken);
        if (scan is null)
        {
            scan = new StocktakeScan
            {
                StocktakeId = id,
                Value = value,
                ObjectType = label?.ObjectType,
                ObjectId = label?.ObjectId,
                RecountOfPalletId = recountOf,
                ScannedByUserId = userId,
                ScannedAt = timeProvider.GetUtcNow(),
            };
            db.StocktakeScans.Add(scan);
        }
        else if (recountOf is not null)
        {
            scan.RecountOfPalletId = recountOf;
            scan.ScannedByUserId = userId;
            scan.ScannedAt = timeProvider.GetUtcNow();
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result<StocktakeScanDto>.Success((await ScanDtosAsync([scan], cancellationToken))[0]);
    }

    public async Task<Result<StocktakeRecountDto>> StartRecountAsync(
        int id,
        StocktakeScanRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var counting = await CountingAsync(id, cancellationToken);
        if (!counting.IsSuccess)
        {
            return Refused<StocktakeRecountDto>(counting);
        }

        if (NotCounted<StocktakeRecountDto>(counting.Value!, BarcodeObjectType.Pallet) is { } notCounted)
        {
            return notCounted;
        }

        var value = RollCode.AsBarcode(request.Value ?? string.Empty);
        var label = value.Length == 0 ? null : await LabelAsync(value, cancellationToken);
        if (label is not { ObjectType: BarcodeObjectType.Pallet })
        {
            return Invalid<StocktakeRecountDto>("Scan the pallet's label to recount it.", "stocktake.recountNeedsPallet");
        }

        var scan = await db.StocktakeScans.FirstOrDefaultAsync(
            s => s.StocktakeId == id && s.Value == value, cancellationToken);
        if (scan is null)
        {
            scan = new StocktakeScan
            {
                StocktakeId = id,
                Value = value,
                ObjectType = BarcodeObjectType.Pallet,
                ObjectId = label.ObjectId,
                ScannedByUserId = userId,
                ScannedAt = timeProvider.GetUtcNow(),
            };
            db.StocktakeScans.Add(scan);
        }

        scan.IsRecount = true;
        await db.SaveChangesAsync(cancellationToken);

        return Result<StocktakeRecountDto>.Success(
            (await RecountsAsync(id, cancellationToken)).Single(r => r.PalletId == label.ObjectId));
    }

    public async Task<Result<bool>> RemoveScanAsync(int id, int scanId, CancellationToken cancellationToken = default)
    {
        var counting = await CountingAsync(id, cancellationToken);
        if (!counting.IsSuccess)
        {
            return Refused<bool>(counting);
        }

        var scan = await db.StocktakeScans.FirstOrDefaultAsync(s => s.Id == scanId && s.StocktakeId == id, cancellationToken);
        if (scan is null)
        {
            return Result<bool>.Failure(ErrorCode.NotFound, "That scan is not in this stocktake.", "stocktake.scanNotFound");
        }

        // A pallet taken back takes its recount with it: the bags counted onto it stand as
        // scanned loose, which is where they were found if not on this pallet.
        if (scan is { ObjectType: BarcodeObjectType.Pallet, ObjectId: { } palletId })
        {
            await db.StocktakeScans
                .Where(s => s.StocktakeId == id && s.RecountOfPalletId == palletId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.RecountOfPalletId, (int?)null), cancellationToken);
        }

        // A container this stocktake gave its label goes with its scan: it never joined the
        // stock, and nothing else says it exists.
        if (scan is { ObjectType: BarcodeObjectType.Container, ObjectId: { } containerId })
        {
            await DiscardContainersAsync(
                db.RecycledContainers.Where(c => c.Id == containerId && c.CountedAtStocktakeId == id),
                cancellationToken);
        }

        db.StocktakeScans.Remove(scan);
        await db.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }

    public async Task<Result<StocktakeScanDto>> SetWeightAsync(
        int id,
        int scanId,
        StocktakeWeightRequest request,
        CancellationToken cancellationToken = default)
    {
        var counting = await CountingAsync(id, cancellationToken);
        if (!counting.IsSuccess)
        {
            return Refused<StocktakeScanDto>(counting);
        }

        var scan = await db.StocktakeScans.FirstOrDefaultAsync(s => s.Id == scanId && s.StocktakeId == id, cancellationToken);
        if (scan is null)
        {
            return Result<StocktakeScanDto>.Failure(
                ErrorCode.NotFound, "That scan is not in this stocktake.", "stocktake.scanNotFound");
        }

        if (scan.ObjectType != BarcodeObjectType.Container)
        {
            return Invalid<StocktakeScanDto>(
                "Only a container of recycled material is weighed.", "stocktake.onlyContainersWeighed");
        }

        var weight = Kilograms(request.Weight);
        if (weight < 0)
        {
            return Invalid<StocktakeScanDto>("A container cannot weigh less than nothing.", "stocktake.weightBelowZero");
        }

        var fresh = await db.RecycledContainers.FirstOrDefaultAsync(
            c => c.Id == scan.ObjectId && c.CountedAtStocktakeId == id, cancellationToken);
        if (fresh is not null)
        {
            // Its weight is all there is to it, so it always has one.
            if (weight is not > 0)
            {
                return Invalid<StocktakeScanDto>("Weigh the container.", "recycler.weighContainer");
            }

            fresh.Weight = weight.Value;
        }

        scan.CountedWeight = weight;
        await db.SaveChangesAsync(cancellationToken);
        return Result<StocktakeScanDto>.Success((await ScanDtosAsync([scan], cancellationToken))[0]);
    }

    public async Task<Result<StocktakeScanDto>> AddContainerAsync(
        int id,
        StocktakeContainerRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var counting = await CountingAsync(id, cancellationToken);
        if (!counting.IsSuccess)
        {
            return Refused<StocktakeScanDto>(counting);
        }

        if (NotCounted<StocktakeScanDto>(counting.Value!, BarcodeObjectType.Container) is { } notCounted)
        {
            return notCounted;
        }

        var weight = Kilograms(request.Weight)!.Value;
        if (weight <= 0)
        {
            return Invalid<StocktakeScanDto>("Weigh the container.", "recycler.weighContainer");
        }

        var colour = await db.Colors.FirstOrDefaultAsync(c => c.Id == request.ColorId && c.IsActive, cancellationToken);
        if (colour is null)
        {
            return Invalid<StocktakeScanDto>("Choose the colour of what is in the container.", "recycler.chooseColour");
        }

        if (!ContainerLabels.ValidOffset(request.UtcOffsetMinutes))
        {
            return Result<StocktakeScanDto>.Failure(ErrorCode.ValidationFailed, ContainerLabels.BadOffset);
        }

        var material = await RecycledPiles.ForColourAsync(db, colour.Id, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Its code now, so the label is stuck on while the man is standing at it; its stock
        // only when the stocktake is applied, so nothing is left in it until then.
        var container = new RecycledContainer
        {
            CountedAtStocktakeId = id,
            ColorId = colour.Id,
            MaterialId = material?.Id,
            Weight = weight,
            RemainingWeight = 0m,
            RecordedByUserId = userId,
            RecordedAt = timeProvider.GetUtcNow(),
        };
        db.RecycledContainers.Add(container);
        await db.SaveChangesAsync(cancellationToken);
        var code = await ContainerLabels.GiveCodeAsync(db, container, request.UtcOffsetMinutes, cancellationToken);

        var scan = new StocktakeScan
        {
            StocktakeId = id,
            Value = code,
            ObjectType = BarcodeObjectType.Container,
            ObjectId = container.Id,
            CountedWeight = weight,
            ScannedByUserId = userId,
            ScannedAt = timeProvider.GetUtcNow(),
        };
        db.StocktakeScans.Add(scan);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result<StocktakeScanDto>.Success((await ScanDtosAsync([scan], cancellationToken))[0]);
    }

    // ---------- review and apply ----------

    public async Task<Result<StocktakeReviewDto>> ReviewAsync(int id, CancellationToken cancellationToken = default)
    {
        var stocktake = await db.Stocktakes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (stocktake is null)
        {
            return NotFound<StocktakeReviewDto>();
        }

        if (stocktake.Status != StocktakeStatus.Counting)
        {
            return Invalid<StocktakeReviewDto>(
                "This stocktake is closed. Its changes are on its page.", "stocktake.notCounting");
        }

        var plan = await PlanAsync(stocktake, cancellationToken);
        return Result<StocktakeReviewDto>.Success(new StocktakeReviewDto(
            stocktake.Id,
            stocktake.Number,
            plan.RollsExpected,
            plan.BagsExpected,
            plan.PalletsExpected,
            plan.RollsScanned,
            plan.BagsScanned,
            plan.PalletsScanned,
            plan.Lines.Select(l => l.ToDto()).ToList(),
            plan.Containers.Expected,
            plan.Containers.Scanned,
            plan.Containers.Materials));
    }

    public async Task<Result<StocktakeDto>> ApplyAsync(
        int id,
        ApplyStocktakeRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var counting = await CountingAsync(id, cancellationToken);
        if (!counting.IsSuccess)
        {
            return Refused<StocktakeDto>(counting);
        }

        var stocktake = await db.Stocktakes.FirstAsync(s => s.Id == id, cancellationToken);
        var excluded = (request.Excluded ?? []).ToHashSet(StringComparer.Ordinal);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Worked out again now, from the same scans, on rows this context will write.
        var plan = await PlanAsync(stocktake, cancellationToken);
        var applying = plan.Lines.Where(l => l.CanApply && !excluded.Contains(l.Key)).ToList();
        var context = new ApplyContext(
            timeProvider.GetUtcNow(),
            userId,
            $"Stocktake {stocktake.Number.ToString(CultureInfo.InvariantCulture)}");

        // Pallets first, so a bag knows whether the pallet it stands on is being written off
        // with it; then what comes off a pallet, saved before anything goes onto one — a bag
        // is on one pallet at a time, and the database checks it row by row.
        foreach (var line in applying.OrderBy(l => l.Order))
        {
            line.Apply!(context);
        }

        await db.SaveChangesAsync(cancellationToken);

        foreach (var put in context.PutOn)
        {
            db.BagPalletAssignments.Add(put);
        }

        await db.SaveChangesAsync(cancellationToken);

        // A recounted pallet is as full as the bags now on it.
        foreach (var pallet in plan.Recounted)
        {
            FitToBags(pallet, context);
        }

        // The recycled material's ledger, a movement for each container and why (section
        // 19.75). What goes in before what goes out: the ledger refuses to pass below
        // nothing, and would on the way to a total that is right.
        foreach (var move in context.StockMoves.Where(m => m.Change != 0).OrderByDescending(m => m.Change))
        {
            var posted = await ledger.PostAsync(
                move.MaterialId,
                move.Change > 0 ? MovementTypeNames.AdjustmentIn : MovementTypeNames.AdjustmentOut,
                Math.Abs(move.Change),
                userId,
                move.Note,
                cancellationToken: cancellationToken);
            if (!posted.IsSuccess)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Result<StocktakeDto>.Failure(
                    posted.ErrorCode, posted.Message ?? "The recycled material's stock could not be moved.");
            }
        }

        // One left unticked never joined the stock: its label stops working.
        await DiscardContainersAsync(
            db.RecycledContainers.Where(c => c.CountedAtStocktakeId == id && c.RemainingWeight == 0),
            cancellationToken);

        db.StocktakeChanges.AddRange(applying.Select(l => new StocktakeChange
        {
            StocktakeId = id,
            Kind = Enum.Parse<StocktakeChangeKind>(l.Group),
            ObjectType = l.ObjectType,
            ObjectId = l.ObjectId,
            Code = Cut(l.Code, 60),
            Description = Cut(l.Description, 200),
            Was = Cut(l.Was, 200),
            Now = Cut(l.Now, 200),
        }));

        stocktake.Status = StocktakeStatus.Applied;
        stocktake.AppliedByUserId = userId;
        stocktake.AppliedAt = context.Now;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Stocktake {Number} applied by user {UserId}: {Count} changes, {Left} left out",
            stocktake.Number, userId, applying.Count, plan.Lines.Count(l => l.CanApply) - applying.Count);

        db.ChangeTracker.Clear();
        return await GetAsync(id, cancellationToken);
    }

    public async Task<Result<StocktakeDto>> CancelAsync(int id, int userId, CancellationToken cancellationToken = default)
    {
        var counting = await CountingAsync(id, cancellationToken);
        if (!counting.IsSuccess)
        {
            return Refused<StocktakeDto>(counting);
        }

        await DiscardContainersAsync(
            db.RecycledContainers.Where(c => c.CountedAtStocktakeId == id), cancellationToken);

        var stocktake = await db.Stocktakes.FirstAsync(s => s.Id == id, cancellationToken);
        stocktake.Status = StocktakeStatus.Cancelled;
        stocktake.CancelledByUserId = userId;
        stocktake.CancelledAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);

        return Result<StocktakeDto>.Success(await ToDtoAsync(stocktake, cancellationToken));
    }

    public async Task<Result<byte[]>> ExcelAsync(int id, CancellationToken cancellationToken = default)
    {
        var stocktake = await db.Stocktakes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (stocktake is null)
        {
            return NotFound<byte[]>();
        }

        IReadOnlyList<StocktakeReviewLineDto> lines;
        if (stocktake.Status == StocktakeStatus.Counting)
        {
            lines = (await PlanAsync(stocktake, cancellationToken)).Lines.Select(l => l.ToDto()).ToList();
        }
        else
        {
            lines = (await db.StocktakeChanges.AsNoTracking()
                    .Where(c => c.StocktakeId == id)
                    .OrderBy(c => c.Id)
                    .ToListAsync(cancellationToken))
                .Select(c => new StocktakeReviewLineDto(
                    string.Empty, c.Kind.ToString(), KindOf(c.ObjectType, c.ObjectId), c.Code, c.Description, c.Was, c.Now, true))
                .ToList();
        }

        return Result<byte[]>.Success(StocktakeExcel.Build(stocktake, lines));
    }

    // ---------- the plan: what the count says, against what the system says ----------

    private sealed record Plan(
        List<PlanLine> Lines,
        List<WoodenPallet> Recounted,
        int RollsExpected,
        int BagsExpected,
        int PalletsExpected,
        int RollsScanned,
        int BagsScanned,
        int PalletsScanned,
        ContainerCount Containers);

    private sealed record ContainerCount(int Expected, int Scanned, IReadOnlyList<StocktakeRecycledDto> Materials);

    /// <summary>One difference, and what applying it does.</summary>
    private sealed record PlanLine(
        string Group,
        BarcodeObjectType? ObjectType,
        int ObjectId,
        string Code,
        string Description,
        string Was,
        string Now,
        Action<ApplyContext>? Apply)
    {
        public string Key => $"{KindOf(ObjectType, ObjectId)}-{ObjectId.ToString(CultureInfo.InvariantCulture)}";

        public bool CanApply => Apply is not null;

        /// <summary>Pallets before bags (see <see cref="ApplyAsync"/>); the rest in any order.</summary>
        public int Order => ObjectType switch
        {
            BarcodeObjectType.Pallet => 0,
            BarcodeObjectType.Bag => 1,
            BarcodeObjectType.Roll => 2,
            BarcodeObjectType.Container => 3,
            _ => 4,
        };

        public StocktakeReviewLineDto ToDto() =>
            new(Key, Group, KindOf(ObjectType, ObjectId), Code, Description, Was, Now, CanApply);
    }

    /// <summary>
    /// What a line is about, as the screen names it. Without a label's kind it is a label
    /// nobody knows, or a material's stock that is in no container.
    /// </summary>
    private static string KindOf(BarcodeObjectType? type, int objectId) =>
        type?.ToString() ?? (objectId == 0 ? "Label" : "Material");

    private sealed record StockMove(int MaterialId, decimal Change, string Note);

    private sealed class ApplyContext(DateTimeOffset now, int userId, string reason)
    {
        public DateTimeOffset Now { get; } = now;

        public int UserId { get; } = userId;

        /// <summary>"Stocktake 3" — the reason written on everything it changed.</summary>
        public string Reason { get; } = reason;

        /// <summary>Bags going onto a pallet, added once every bag coming off one is saved.</summary>
        public List<BagPalletAssignment> PutOn { get; } = [];

        /// <summary>What the recycled containers counted change in the store's ledger.</summary>
        public List<StockMove> StockMoves { get; } = [];
    }

    private async Task<Plan> PlanAsync(Stocktake stocktake, CancellationToken cancellationToken)
    {
        var stocktakeId = stocktake.Id;
        // What was not chosen is never read, so it can be neither missing nor changed.
        var countsRolls = stocktake.CountsRolls;
        var countsBags = stocktake.CountsBagsAndPallets;
        var scans = await db.StocktakeScans.Where(s => s.StocktakeId == stocktakeId).ToListAsync(cancellationToken);
        var lines = new List<PlanLine>();

        // Labels nobody knows: shown to be looked into, nothing to apply.
        lines.AddRange(scans.Where(s => s.ObjectType is null).Select(s => new PlanLine(
            "Unknown", null, 0, s.Value, "Nothing in the system has this label", "—", "—", null)));

        var scannedRolls = IdsOf(scans, BarcodeObjectType.Roll);
        var scannedBags = IdsOf(scans, BarcodeObjectType.Bag);
        var scannedPallets = IdsOf(scans, BarcodeObjectType.Pallet);
        var recountedIds = scans
            .Where(s => s is { ObjectType: BarcodeObjectType.Pallet, IsRecount: true, ObjectId: not null })
            .Select(s => s.ObjectId!.Value)
            .ToHashSet();
        var bagRecountedOnto = scans
            .Where(s => s is { ObjectType: BarcodeObjectType.Bag, ObjectId: not null, RecountOfPalletId: not null })
            .ToDictionary(s => s.ObjectId!.Value, s => s.RecountOfPalletId!.Value);

        // ---- pallets ----
        var pallets = await db.WoodenPallets
            .Include(p => p.Product)
            .Include(p => p.Color)
            .Include(p => p.Assignments).ThenInclude(a => a.ProducedBag)
            .Where(p => countsBags
                        && ((p.CancelledAt == null && p.WrittenOffAt == null && p.ShippedAt == null)
                            || scannedPallets.Contains(p.Id)))
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        var palletById = pallets.ToDictionary(p => p.Id);
        var emptiedByDispatch = (await db.PalletDispatches
                .Where(d => d.EmptiedPallet && d.ReversedAt == null && scannedPallets.Contains(d.WoodenPalletId))
                .Select(d => d.WoodenPalletId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var palletCodes = await CodesAsync(BarcodeObjectType.Pallet, pallets.Select(p => p.Id), cancellationToken);
        string PalletCode(int palletId) =>
            palletCodes.GetValueOrDefault(palletId)
            ?? $"Pallet {(palletById.TryGetValue(palletId, out var p) ? p.PalletNumber : palletId).ToString(CultureInfo.InvariantCulture)}";
        string PalletWhat(WoodenPallet p) =>
            Words(p.Product?.Name, p.Color?.Name, $"{p.Assignments.Count(a => a.IsOnPallet).ToString(CultureInfo.InvariantCulture)} bags");

        var expectedPallets = pallets.Where(InStock).ToList();
        var writtenOffPallets = new HashSet<int>();
        foreach (var pallet in pallets)
        {
            var scanned = scannedPallets.Contains(pallet.Id);
            var status = pallet.Status;
            if (InStock(pallet) && !scanned)
            {
                writtenOffPallets.Add(pallet.Id);
                lines.Add(new PlanLine("Missing", BarcodeObjectType.Pallet, pallet.Id, PalletCode(pallet.Id), PalletWhat(pallet),
                    Spaced(status), "Written off", c =>
                    {
                        pallet.WrittenOffAt = c.Now;
                        pallet.WrittenOffByUserId = c.UserId;
                        pallet.WrittenOffReason = $"Not found at {c.Reason}";
                    }));
            }
            else if (scanned && status == PalletStatus.WrittenOff)
            {
                lines.Add(new PlanLine("Found", BarcodeObjectType.Pallet, pallet.Id, PalletCode(pallet.Id), PalletWhat(pallet),
                    "Written off", "In stock", c =>
                    {
                        pallet.WrittenOffAt = null;
                        pallet.WrittenOffByUserId = null;
                        pallet.WrittenOffReason = null;
                    }));
            }
            else if (scanned && status == PalletStatus.Shipped && !emptiedByDispatch.Contains(pallet.Id))
            {
                lines.Add(new PlanLine("Found", BarcodeObjectType.Pallet, pallet.Id, PalletCode(pallet.Id), PalletWhat(pallet),
                    "Shipped", "In stock", c =>
                    {
                        pallet.ShippedAt = null;
                        pallet.ShippedByUserId = null;
                        pallet.ShippingReversedAt = c.Now;
                        pallet.ShippingReversedByUserId = c.UserId;
                        pallet.ShippingReversalReason = $"Found at {c.Reason}";
                    }));
            }
            else if (scanned && status is PalletStatus.Cancelled or PalletStatus.Shipped)
            {
                lines.Add(new PlanLine("Attention", BarcodeObjectType.Pallet, pallet.Id, PalletCode(pallet.Id), PalletWhat(pallet),
                    status == PalletStatus.Cancelled ? "Cancelled" : "Sent out bag by bag",
                    "Not changed — look at it", null));
            }
        }

        // ---- bags ----
        var bags = await db.ProducedBags
            .Include(b => b.Product)
            .Include(b => b.Color)
            .Where(b => countsBags
                        && (b.Status == ProducedBagStatus.Available || b.Status == ProducedBagStatus.Assigned
                            || scannedBags.Contains(b.Id)))
            .ToListAsync(cancellationToken);
        var bagIds = bags.Select(b => b.Id).ToList();
        // A bag's live assignment, whether it stands on its pallet or left with a dispatch.
        var activeOf = pallets
            .SelectMany(p => p.Assignments)
            .Concat(await db.BagPalletAssignments
                .Include(a => a.WoodenPallet)
                .Where(a => a.ReversedAt == null && bagIds.Contains(a.ProducedBagId))
                .ToListAsync(cancellationToken))
            .Where(a => a.ReversedAt == null)
            .GroupBy(a => a.ProducedBagId)
            .ToDictionary(g => g.Key, g => g.First());
        var bagCodes = await CodesAsync(BarcodeObjectType.Bag, bagIds, cancellationToken);

        var bagsExpected = 0;
        foreach (var bag in bags)
        {
            var code = bagCodes.GetValueOrDefault(bag.Id, $"Bag {bag.Id.ToString(CultureInfo.InvariantCulture)}");
            var what = Words(bag.Product?.Name, bag.Color?.Name);
            activeOf.TryGetValue(bag.Id, out var on);
            var onPallet = on is { IsOnPallet: true } ? on : null;
            var standsOn = onPallet is null ? null : palletById.GetValueOrDefault(onPallet.WoodenPalletId);
            var expected = bag.Status == ProducedBagStatus.Available
                           || (bag.Status == ProducedBagStatus.Assigned && standsOn is not null && InStock(standsOn));
            if (expected)
            {
                bagsExpected++;
            }

            var was = WhereBagIs(bag, on, PalletCode);

            if (bag.Status is ProducedBagStatus.Defective or ProducedBagStatus.Cancelled)
            {
                if (scannedBags.Contains(bag.Id))
                {
                    lines.Add(new PlanLine("Attention", BarcodeObjectType.Bag, bag.Id, code, what, was,
                        "Not changed — look at it", null));
                }

                continue;
            }

            // Where the count found it: on a pallet it was recounted onto, loose, on a pallet
            // counted whole that it is recorded on — or nowhere.
            int? foundOn = bagRecountedOnto.TryGetValue(bag.Id, out var recountPallet) ? recountPallet : null;
            var foundLoose = foundOn is null && scannedBags.Contains(bag.Id);
            var foundWithPallet = foundOn is null && !foundLoose && standsOn is not null
                                  && scannedPallets.Contains(standsOn.Id) && !recountedIds.Contains(standsOn.Id);

            if (foundOn is { } target)
            {
                if (onPallet?.WoodenPalletId == target && bag.Status == ProducedBagStatus.Assigned)
                {
                    continue;
                }

                var pallet = palletById.GetValueOrDefault(target);
                if (pallet is null || (pallet.ProductId is { } product && (product != bag.ProductId || pallet.ColorId != bag.ColorId)))
                {
                    lines.Add(new PlanLine("Attention", BarcodeObjectType.Bag, bag.Id, code, what, was,
                        $"Counted on {PalletCode(target)}, which holds another product or colour — not changed", null));
                    continue;
                }

                lines.Add(new PlanLine(
                    bag.Status is ProducedBagStatus.Dispatched or ProducedBagStatus.WrittenOff ? "Found" : "Moved",
                    BarcodeObjectType.Bag, bag.Id, code, what, was, $"On {PalletCode(target)}", c =>
                    {
                        TakeOff(on, c);
                        ClearWriteOff(bag);
                        bag.Status = ProducedBagStatus.Assigned;
                        // The first bag on an empty pallet gives it its product and colour.
                        if (pallet.ProductId is null)
                        {
                            pallet.ProductId = bag.ProductId;
                            pallet.ColorId = bag.ColorId;
                        }

                        c.PutOn.Add(new BagPalletAssignment
                        {
                            ProducedBagId = bag.Id,
                            WoodenPalletId = pallet.Id,
                            AssignedByUserId = c.UserId,
                            AssignedAt = c.Now,
                            ShiftLineId = pallet.ShiftLineId,
                        });
                    }));
            }
            else if (foundLoose)
            {
                if (bag.Status == ProducedBagStatus.Available)
                {
                    continue;
                }

                // Scanned on its own, but its pallet was counted whole too: most likely it was
                // scanned on the pallet by mistake. Left there, for someone to look at.
                if (standsOn is not null && scannedPallets.Contains(standsOn.Id) && !recountedIds.Contains(standsOn.Id))
                {
                    lines.Add(new PlanLine("Attention", BarcodeObjectType.Bag, bag.Id, code, what, was,
                        $"Scanned on its own, and {PalletCode(standsOn.Id)} was counted whole — left on it", null));
                    continue;
                }

                lines.Add(new PlanLine(
                    bag.Status is ProducedBagStatus.Dispatched or ProducedBagStatus.WrittenOff ? "Found" : "Moved",
                    BarcodeObjectType.Bag, bag.Id, code, what, was, "Loose — to go on a pallet", c =>
                    {
                        TakeOff(on, c);
                        ClearWriteOff(bag);
                        bag.Status = ProducedBagStatus.Available;
                    }));
            }
            else if (expected && !foundWithPallet)
            {
                lines.Add(new PlanLine("Missing", BarcodeObjectType.Bag, bag.Id, code, what, was, "Written off", c =>
                {
                    // Written off with its pallet, it stays on it as the pallet's record; written
                    // off from a pallet that stays, it comes off it.
                    if (onPallet is not null && onPallet.WoodenPallet?.WrittenOffAt is null
                        && palletById.GetValueOrDefault(onPallet.WoodenPalletId)?.WrittenOffAt is null)
                    {
                        TakeOff(onPallet, c);
                    }

                    bag.Status = ProducedBagStatus.WrittenOff;
                    bag.RemovedAt = c.Now;
                    bag.RemovedByUserId = c.UserId;
                    bag.RemovalReason = $"Not found at {c.Reason}";
                }));
            }
        }

        // ---- rolls ----
        var rolls = await db.Rolls
            .Include(r => r.RecipeVersion).ThenInclude(v => v.Family)
            .Include(r => r.Color)
            .Include(r => r.TestReport)
            .Where(r => countsRolls && (RollsInStock.Contains(r.Status) || scannedRolls.Contains(r.Id)))
            .ToListAsync(cancellationToken);
        var rollsExpected = 0;
        foreach (var roll in rolls)
        {
            var what = Words(roll.RecipeVersion.Family.Name, roll.Color.Name, roll.GeneralCode);
            var inStock = RollsInStock.Contains(roll.Status);
            var scanned = scannedRolls.Contains(roll.Id);
            if (inStock)
            {
                rollsExpected++;
            }

            if (inStock && !scanned)
            {
                lines.Add(new PlanLine("Missing", BarcodeObjectType.Roll, roll.Id, roll.RollCode, what,
                    Spaced(roll.Status.ToString()), "Written off", c =>
                    {
                        roll.Status = RollStatus.WrittenOff;
                        roll.RemovedAt = c.Now;
                        roll.RemovedByUserId = c.UserId;
                        roll.RemovalReason = $"Not found at {c.Reason}";
                    }));
            }
            else if (scanned && roll.Status is RollStatus.Processed or RollStatus.WrittenOff)
            {
                var ready = roll.Weight is not null
                            && roll.TestReport?.IsComplete(roll.RecipeVersion.Family.IsAbsorbent) == true;
                lines.Add(new PlanLine("Found", BarcodeObjectType.Roll, roll.Id, roll.RollCode, what,
                    roll.Status == RollStatus.Processed ? "Formed" : "Written off",
                    ready ? "Available" : "Needs test", c =>
                    {
                        roll.Status = ready ? RollStatus.Available : RollStatus.NeedsTest;
                        roll.RemovedAt = null;
                        roll.RemovedByUserId = null;
                        roll.RemovalReason = null;
                    }));
            }
            else if (scanned && !inStock)
            {
                // In the thermo, cancelled or scrapped: a decision somebody made, or a run
                // still open. Shown, not undone.
                lines.Add(new PlanLine("Attention", BarcodeObjectType.Roll, roll.Id, roll.RollCode, what,
                    Spaced(roll.Status.ToString()), "Not changed — look at it", null));
            }
        }

        var containers = stocktake.CountsRecycle
            ? await PlanContainersAsync(stocktakeId, scans, lines, cancellationToken)
            : new ContainerCount(0, 0, []);

        return new Plan(
            lines
                .OrderBy(l => GroupOrder(l.Group))
                .ThenBy(l => l.Order)
                .ThenBy(l => l.Code, StringComparer.Ordinal)
                .ToList(),
            pallets.Where(p => recountedIds.Contains(p.Id)).ToList(),
            rollsExpected,
            bagsExpected,
            expectedPallets.Count,
            scannedRolls.Count,
            scannedBags.Count,
            scannedPallets.Count,
            containers);
    }

    /// <summary>
    /// The containers of recycled material (section 19.75), and the stock that is in none.
    ///
    /// Each container is there with the weight the system has, there with the weight it was
    /// found to have, or not there. What the ledger holds beyond all its containers is loose
    /// stock — from before containers, or typed in by hand — which no ticket can ever take
    /// from: the stocktake takes it off, and what of it is really in the store was given a
    /// container during the count.
    /// </summary>
    private async Task<ContainerCount> PlanContainersAsync(
        int stocktakeId,
        List<StocktakeScan> scans,
        List<PlanLine> lines,
        CancellationToken cancellationToken)
    {
        var scanned = scans
            .Where(s => s is { ObjectType: BarcodeObjectType.Container, ObjectId: not null })
            .GroupBy(s => s.ObjectId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.ScannedAt).First());
        var scannedIds = scanned.Keys.ToList();

        var containers = await db.RecycledContainers
            .Include(c => c.Color)
            .Include(c => c.Material)
            .Where(c => c.ColorId != null && (c.RemainingWeight > 0 || scannedIds.Contains(c.Id)))
            .ToListAsync(cancellationToken);
        var codes = await CodesAsync(BarcodeObjectType.Container, containers.Select(c => c.Id), cancellationToken);
        var counted = new Dictionary<int, decimal>();
        // Read before anything is applied: the ledger is held against what they hold now.
        var held = containers
            .Where(c => c.MaterialId is not null)
            .GroupBy(c => c.MaterialId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(c => c.RemainingWeight));
        var expected = containers.Count(c => c.RemainingWeight > 0);

        foreach (var container in containers)
        {
            var code = codes.GetValueOrDefault(container.Id, $"Container {container.Id.ToString(CultureInfo.InvariantCulture)}");
            var what = Words(container.Material?.Name ?? "Recycled material", container.Color?.Name);
            var now = container.RemainingWeight;
            var isThere = scanned.TryGetValue(container.Id, out var scan);
            var found = !isThere ? 0m : scan!.CountedWeight ?? now;
            if (container.MaterialId is { } materialId)
            {
                counted[materialId] = counted.GetValueOrDefault(materialId) + found;
            }

            if (container.CountedAtStocktakeId == stocktakeId)
            {
                lines.Add(new PlanLine("Found", BarcodeObjectType.Container, container.Id, code, what,
                    "Had no label", $"In stock, {Kg(found)}", c =>
                    {
                        // Its own weight, all of it: nothing was there to be changed.
                        container.RemainingWeight = container.Weight;
                        Move(container, container.Weight, $"Container {code} found at {c.Reason}, with no label", c);
                    }));
            }
            else if (!isThere)
            {
                lines.Add(new PlanLine("Missing", BarcodeObjectType.Container, container.Id, code, what,
                    Kg(now), "Written off", c => CountAs(container, 0m, $"Container {code} not found at {c.Reason}", c)));
            }
            else if (found == now)
            {
                // Empty in the system and only scanned: nobody has said what is in it.
                if (now == 0 && scan!.CountedWeight is null)
                {
                    lines.Add(new PlanLine("Attention", BarcodeObjectType.Container, container.Id, code, what,
                        "Empty", "Weigh it to count what is in it", null));
                }
            }
            else
            {
                lines.Add(new PlanLine(now == 0 ? "Found" : "Weighed", BarcodeObjectType.Container, container.Id, code, what,
                    now == 0 ? "Empty" : Kg(now), found == 0 ? "Empty" : Kg(found), c =>
                        CountAs(container, found, $"Container {code} weighed at {c.Reason}: {Kg(found)}, system had {Kg(now)}", c)));
            }
        }

        var materials = await db.Materials.AsNoTracking()
            .Where(m => m.IsRecycledOutput)
            .OrderBy(m => m.Code)
            .Select(m => new
            {
                m.Id,
                m.Code,
                m.Name,
                InStock = db.MaterialInventory.Where(i => i.MaterialId == m.Id).Select(i => (decimal?)i.CurrentQuantity).FirstOrDefault() ?? 0m,
            })
            .ToListAsync(cancellationToken);
        foreach (var material in materials)
        {
            var loose = material.InStock - held.GetValueOrDefault(material.Id);
            if (loose == 0)
            {
                continue;
            }

            // Less than its containers hold should not happen: every container moves the
            // ledger with it. If it ever has, the containers are what can be counted.
            lines.Add(loose > 0
                ? new PlanLine("Missing", null, material.Id, material.Code, Words(material.Name, "stock in no container"),
                    Kg(loose), "Taken off", c => c.StockMoves.Add(new StockMove(
                        material.Id, -loose, $"In no container at {c.Reason}")))
                : new PlanLine("Found", null, material.Id, material.Code, Words(material.Name, "in containers, not in the stock"),
                    "Not in the stock", Kg(-loose), c => c.StockMoves.Add(new StockMove(
                        material.Id, -loose, $"In containers but not in the stock, put right at {c.Reason}"))));
        }

        return new ContainerCount(
            expected,
            scanned.Count,
            materials
                .Select(m => new StocktakeRecycledDto(m.Code, m.Name, m.InStock, counted.GetValueOrDefault(m.Id)))
                .Where(m => m.InStock != 0 || m.Counted != 0)
                .ToList());
    }

    /// <summary>What is in the container is now this, and the store moves by the difference.</summary>
    private static void CountAs(RecycledContainer container, decimal weight, string note, ApplyContext context)
    {
        var change = weight - container.RemainingWeight;
        container.RemainingWeight = weight;
        container.StocktakeChange += change;
        Move(container, change, note, context);
    }

    private static void Move(RecycledContainer container, decimal change, string note, ApplyContext context)
    {
        if (container.MaterialId is { } materialId)
        {
            context.StockMoves.Add(new StockMove(materialId, change, note));
        }
    }

    /// <summary>
    /// Containers a stocktake gave a label that never joined the stock, and their codes. Left
    /// behind, each would be a label that scans as an empty container nobody ever filled.
    /// </summary>
    private async Task DiscardContainersAsync(
        IQueryable<RecycledContainer> containers,
        CancellationToken cancellationToken)
    {
        var discarded = await containers.ToListAsync(cancellationToken);
        if (discarded.Count == 0)
        {
            return;
        }

        var ids = discarded.Select(c => c.Id).ToList();
        db.Barcodes.RemoveRange(await db.Barcodes
            .Where(b => b.ObjectType == BarcodeObjectType.Container && ids.Contains(b.ObjectId))
            .ToListAsync(cancellationToken));
        db.RecycledContainers.RemoveRange(discarded);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Not shipped, cancelled or written off: in the warehouse, as far as the system knows.</summary>
    private static bool InStock(WoodenPallet pallet) =>
        pallet.Status is PalletStatus.Empty or PalletStatus.Opened or PalletStatus.Completed
            or PalletStatus.ClosedNotFull or PalletStatus.PartlyDispatched;

    private static string WhereBagIs(ProducedBag bag, BagPalletAssignment? on, Func<int, string> palletCode) =>
        bag.Status switch
        {
            ProducedBagStatus.Available => "Loose",
            ProducedBagStatus.Assigned when on is not null => $"On {palletCode(on.WoodenPalletId)}",
            ProducedBagStatus.Dispatched => "Sent out on its own",
            ProducedBagStatus.WrittenOff => "Written off",
            _ => Spaced(bag.Status.ToString()),
        };

    /// <summary>Off the pallet it was recorded on, with the stocktake as the reason.</summary>
    private void TakeOff(BagPalletAssignment? assignment, ApplyContext context)
    {
        if (assignment is null || assignment.ReversedAt is not null)
        {
            return;
        }

        if (db.Entry(assignment).State == EntityState.Detached)
        {
            db.BagPalletAssignments.Attach(assignment);
        }

        assignment.ReversedAt = context.Now;
        assignment.ReversedByUserId = context.UserId;
        assignment.ReversalReason = $"Moved at {context.Reason}";
    }

    private static void ClearWriteOff(ProducedBag bag)
    {
        if (bag.Status != ProducedBagStatus.WrittenOff)
        {
            return;
        }

        bag.RemovedAt = null;
        bag.RemovedByUserId = null;
        bag.RemovalReason = null;
    }

    /// <summary>
    /// A recounted pallet is full when its bags reach the product's bags per pallet, and
    /// closed not full when they fall short of it once it had been finished.
    /// </summary>
    private void FitToBags(WoodenPallet pallet, ApplyContext context)
    {
        if (pallet.Status is PalletStatus.WrittenOff or PalletStatus.Cancelled or PalletStatus.Shipped)
        {
            return;
        }

        var onIt = db.BagPalletAssignments.Local.Count(a => a.WoodenPalletId == pallet.Id && a.IsOnPallet);
        var full = pallet.Product is { BagsPerPallet: > 0 } product && onIt >= product.BagsPerPallet;
        if (full && pallet.CompletedAt is null)
        {
            pallet.CompletedAt = context.Now;
            pallet.ClosedAt = null;
            pallet.ClosedByUserId = null;
        }
        else if (!full && pallet.CompletedAt is not null && onIt > 0)
        {
            pallet.CompletedAt = null;
            pallet.ClosedAt = context.Now;
            pallet.ClosedByUserId = context.UserId;
        }
    }

    private static int GroupOrder(string group) => group switch
    {
        "Missing" => 0,
        "Found" => 1,
        "Moved" => 2,
        "Weighed" => 3,
        "Attention" => 4,
        _ => 5,
    };

    // ---------- helpers ----------

    private static HashSet<int> IdsOf(List<StocktakeScan> scans, BarcodeObjectType type) =>
        scans.Where(s => s.ObjectType == type && s.ObjectId is not null).Select(s => s.ObjectId!.Value).ToHashSet();

    private sealed record Label(BarcodeObjectType ObjectType, int ObjectId);

    /// <summary>What a label names — a replaced one too: it is still that roll, bag, pallet or container.</summary>
    private async Task<Label?> LabelAsync(string value, CancellationToken cancellationToken)
    {
        var barcode = await db.Barcodes.AsNoTracking()
            .Where(b => b.Value == value)
            .OrderByDescending(b => b.IsActive)
            .FirstOrDefaultAsync(cancellationToken);
        if (barcode is not null)
        {
            return new Label(barcode.ObjectType, barcode.ObjectId);
        }

        // A roll by its code, typed off the roll when its label is torn.
        var rollId = await db.Rolls.Where(r => r.RollCode.ToUpper() == value).Select(r => (int?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return rollId is null ? null : new Label(BarcodeObjectType.Roll, rollId.Value);
    }

    private async Task<Dictionary<int, string>> CodesAsync(
        BarcodeObjectType type,
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        return (await db.Barcodes.AsNoTracking()
                .Where(b => b.ObjectType == type && b.IsActive && wanted.Contains(b.ObjectId))
                .Select(b => new { b.ObjectId, b.Value })
                .ToListAsync(cancellationToken))
            .GroupBy(b => b.ObjectId)
            .ToDictionary(g => g.Key, g => g.First().Value);
    }

    private async Task<Result<Stocktake>> CountingAsync(int id, CancellationToken cancellationToken)
    {
        var stocktake = await db.Stocktakes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (stocktake is null)
        {
            return Result<Stocktake>.Failure(ErrorCode.NotFound, "This stocktake does not exist.", "stocktake.notFound");
        }

        return stocktake.Status == StocktakeStatus.Counting
            ? Result<Stocktake>.Success(stocktake)
            : Result<Stocktake>.Failure(
                ErrorCode.ValidationFailed,
                "This stocktake is closed. Nothing more can be counted on it.",
                "stocktake.notCounting");
    }

    /// <summary>
    /// Refuses what this stocktake was not opened to count (section 19.76), at the scanner,
    /// where the man can put it aside. Null when it counts it, or nobody knows the label.
    /// </summary>
    private static Result<T>? NotCounted<T>(Stocktake stocktake, BarcodeObjectType? type) => type switch
    {
        BarcodeObjectType.Roll when !stocktake.CountsRolls =>
            Invalid<T>("This stocktake does not count rolls.", "stocktake.rollsNotCounted"),
        BarcodeObjectType.Bag or BarcodeObjectType.Pallet when !stocktake.CountsBagsAndPallets =>
            Invalid<T>("This stocktake does not count bags and pallets.", "stocktake.bagsNotCounted"),
        BarcodeObjectType.Container when !stocktake.CountsRecycle =>
            Invalid<T>("This stocktake does not count recycle.", "stocktake.recycleNotCounted"),
        _ => null,
    };

    private async Task<StocktakeDto> ToDtoAsync(Stocktake stocktake, CancellationToken cancellationToken)
    {
        var counts = await db.StocktakeScans
            .Where(s => s.StocktakeId == stocktake.Id)
            .GroupBy(s => s.ObjectType)
            .Select(g => new { Type = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        int Count(BarcodeObjectType? type) => counts.FirstOrDefault(c => c.Type == type)?.Count ?? 0;

        var recent = await db.StocktakeScans
            .Where(s => s.StocktakeId == stocktake.Id)
            .OrderByDescending(s => s.ScannedAt).ThenByDescending(s => s.Id)
            .Take(RecentScans)
            .ToListAsync(cancellationToken);

        var changes = stocktake.Status == StocktakeStatus.Applied
            ? (await db.StocktakeChanges.AsNoTracking()
                    .Where(c => c.StocktakeId == stocktake.Id)
                    .OrderBy(c => c.Id)
                    .ToListAsync(cancellationToken))
                .Select(c => new StocktakeChangeDto(c.Kind.ToString(), KindOf(c.ObjectType, c.ObjectId), c.Code, c.Description, c.Was, c.Now))
                .ToList()
            : [];

        var names = await UserNamesAsync([stocktake.OpenedByUserId, stocktake.AppliedByUserId ?? 0], cancellationToken);

        return new StocktakeDto(
            stocktake.Id,
            stocktake.Number,
            stocktake.Status.ToString(),
            names.GetValueOrDefault(stocktake.OpenedByUserId, "—"),
            stocktake.OpenedAt,
            stocktake.AppliedByUserId is { } by ? names.GetValueOrDefault(by, "—") : null,
            stocktake.AppliedAt,
            Count(BarcodeObjectType.Roll),
            Count(BarcodeObjectType.Bag),
            Count(BarcodeObjectType.Pallet),
            Count(null),
            await ScanDtosAsync(recent, cancellationToken),
            await RecountsAsync(stocktake.Id, cancellationToken),
            changes,
            Count(BarcodeObjectType.Container),
            stocktake.CountsRolls,
            stocktake.CountsBagsAndPallets,
            stocktake.CountsRecycle);
    }

    private async Task<IReadOnlyList<StocktakeRecountDto>> RecountsAsync(int stocktakeId, CancellationToken cancellationToken)
    {
        var recounted = await db.StocktakeScans
            .Where(s => s.StocktakeId == stocktakeId && s.IsRecount && s.ObjectId != null)
            .Select(s => new { PalletId = s.ObjectId!.Value, s.Value })
            .ToListAsync(cancellationToken);
        var ids = recounted.Select(r => r.PalletId).ToList();

        var scanned = await db.StocktakeScans
            .Where(s => s.StocktakeId == stocktakeId && s.RecountOfPalletId != null && ids.Contains(s.RecountOfPalletId.Value))
            .GroupBy(s => s.RecountOfPalletId!.Value)
            .Select(g => new { PalletId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var recorded = await db.BagPalletAssignments
            .Where(a => ids.Contains(a.WoodenPalletId) && a.ReversedAt == null && a.PalletDispatchId == null)
            .GroupBy(a => a.WoodenPalletId)
            .Select(g => new { PalletId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        return recounted
            .Select(r => new StocktakeRecountDto(
                r.PalletId,
                r.Value,
                scanned.FirstOrDefault(s => s.PalletId == r.PalletId)?.Count ?? 0,
                recorded.FirstOrDefault(s => s.PalletId == r.PalletId)?.Count ?? 0))
            .ToList();
    }

    private async Task<List<StocktakeScanDto>> ScanDtosAsync(List<StocktakeScan> scans, CancellationToken cancellationToken)
    {
        var rollIds = scans.Where(s => s.ObjectType == BarcodeObjectType.Roll).Select(s => s.ObjectId!.Value).ToList();
        var bagIds = scans.Where(s => s.ObjectType == BarcodeObjectType.Bag).Select(s => s.ObjectId!.Value).ToList();
        var palletIds = scans.Where(s => s.ObjectType == BarcodeObjectType.Pallet).Select(s => s.ObjectId!.Value)
            .Concat(scans.Where(s => s.RecountOfPalletId != null).Select(s => s.RecountOfPalletId!.Value))
            .ToList();

        var rolls = await db.Rolls.AsNoTracking().Where(r => rollIds.Contains(r.Id))
            .Select(r => new { r.Id, r.RollCode, Family = r.RecipeVersion.Family.Name, Colour = r.Color.Name, r.Status })
            .ToDictionaryAsync(r => r.Id, cancellationToken);
        var bags = await db.ProducedBags.AsNoTracking().Where(b => bagIds.Contains(b.Id))
            .Select(b => new { b.Id, Product = b.Product.Name, Colour = b.Color.Name, b.Status })
            .ToDictionaryAsync(b => b.Id, cancellationToken);
        var pallets = await db.WoodenPallets.AsNoTracking().Where(p => palletIds.Contains(p.Id))
            .Select(p => new { p.Id, Product = p.Product != null ? p.Product.Name : null, Colour = p.Color != null ? p.Color.Name : null })
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var containerIds = scans.Where(s => s.ObjectType == BarcodeObjectType.Container).Select(s => s.ObjectId!.Value).ToList();
        var containers = await db.RecycledContainers.AsNoTracking().Where(c => containerIds.Contains(c.Id))
            .Select(c => new
            {
                c.Id,
                c.RemainingWeight,
                c.CountedAtStocktakeId,
                Material = c.Material != null ? c.Material.Name : null,
                Colour = c.Color != null ? c.Color.Name : null,
            })
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var palletCodes = await CodesAsync(BarcodeObjectType.Pallet, palletIds, cancellationToken);
        var names = await UserNamesAsync(scans.Select(s => s.ScannedByUserId), cancellationToken);

        return scans.Select(s =>
        {
            var (code, product, colour, state) = s.ObjectType switch
            {
                BarcodeObjectType.Roll when rolls.TryGetValue(s.ObjectId!.Value, out var r) =>
                    (r.RollCode, r.Family, r.Colour, Spaced(r.Status)),
                BarcodeObjectType.Bag when bags.TryGetValue(s.ObjectId!.Value, out var b) =>
                    (s.Value, b.Product, b.Colour, Spaced(b.Status)),
                BarcodeObjectType.Pallet when pallets.TryGetValue(s.ObjectId!.Value, out var p) =>
                    (s.Value, p.Product, p.Colour, null),
                BarcodeObjectType.Container when containers.TryGetValue(s.ObjectId!.Value, out var c) =>
                    (s.Value, c.Material, c.Colour, null),
                _ => (s.Value, (string?)null, (string?)null, (string?)null),
            };

            var container = s.ObjectType == BarcodeObjectType.Container
                ? containers.GetValueOrDefault(s.ObjectId!.Value)
                : null;
            var isNew = container is not null && container.CountedAtStocktakeId == s.StocktakeId;

            return new StocktakeScanDto(
                s.Id,
                s.Value,
                s.ObjectType?.ToString(),
                code,
                s.ObjectType is null ? "Unknown label" : Words(product, colour, state),
                s.IsRecount,
                s.RecountOfPalletId is { } on ? palletCodes.GetValueOrDefault(on, $"Pallet {on.ToString(CultureInfo.InvariantCulture)}") : null,
                names.GetValueOrDefault(s.ScannedByUserId, "—"),
                s.ScannedAt,
                isNew ? null : container?.RemainingWeight,
                s.CountedWeight,
                isNew,
                product,
                colour,
                state);
        }).ToList();
    }

    private async Task<Dictionary<int, string>> UserNamesAsync(IEnumerable<int> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Where(id => id > 0).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        return await db.Set<ApplicationUser>()
            .Where(u => wanted.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
    }

    /// <summary>"NeedsTest" as the screens write it: "Needs test".</summary>
    private static string Spaced(object status) =>
        string.Concat((status.ToString() ?? string.Empty).Select((c, i) =>
            i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));

    private static string Kg(decimal weight) =>
        $"{weight.ToString("0.###", CultureInfo.InvariantCulture)} kg";

    /// <summary>To the gram, as the store keeps it: a finer figure would never match again.</summary>
    private static decimal? Kilograms(decimal? weight) =>
        weight is { } value ? Math.Round(value, 3, MidpointRounding.AwayFromZero) : null;

    private static string Words(params string?[] parts) =>
        string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    private static Result<T> NotFound<T>() =>
        Result<T>.Failure(ErrorCode.NotFound, "This stocktake does not exist.", "stocktake.notFound");

    private static Result<T> Invalid<T>(string message, string code, params string[] args) =>
        Result<T>.Failure(ErrorCode.ValidationFailed, message, code, args);

    private static Result<T> Refused<T>(Result<Stocktake> refusal) =>
        Result<T>.Failure(refusal.ErrorCode, refusal.Message!, refusal.MessageCode!, [.. refusal.MessageArgs ?? []]);
}
