using Colors.Application.Common.Models;
using Colors.Application.Features.Barcodes;
using Colors.Application.Features.Pallets;
using Colors.Domain.Entities.Packaging;
using Colors.Domain.Entities.Production;
using Colors.Domain.Common;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Pallets;

/// <summary>
/// Pallets — specification section 10.
///
/// One rule carries this phase, and the factory gave it in its own words: <i>"when the
/// pallet is empty, the pallet will take the first scanned bag's characteristics."</i>
/// After that every bag must match, and the number that fills the pallet is the
/// product's own — never a number in the code.
/// </summary>
public class PalletService(
    ColorsDbContext db,
    IBarcodeService barcodes,
    TimeProvider timeProvider) : IPalletService
{
    public async Task<Page<PalletSummaryDto>> GetPalletsAsync(
        PalletListFilter? filter = null,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        filter ??= new PalletListFilter();
        page ??= new PageRequest();

        var matching = Filtered(db.WoodenPallets, filter);
        var total = await matching.CountAsync(cancellationToken);

        // Newest first by pallet number, which is unique, so it is the whole cursor. The
        // page is chosen on the bare table and only its own rows are loaded with their
        // bags, so a page costs thirty pallets' bags, never the whole store's.
        var after = Cursor.Decode(page.After, 1)?[0];
        var (ids, next) = await PageReader.ReadAsync(
            matching
                .Where(p => after == null || p.PalletNumber < after)
                .OrderByDescending(p => p.PalletNumber)
                .Select(p => new { p.Id, p.PalletNumber }),
            page,
            p => Cursor.Encode(p.PalletNumber),
            cancellationToken);

        var wanted = ids.Select(p => p.Id).ToList();
        var pallets = (await PalletQuery()
                .Where(p => wanted.Contains(p.Id))
                .ToListAsync(cancellationToken))
            .OrderByDescending(p => p.PalletNumber)
            .ToList();

        var names = await UserNamesAsync(pallets.Select(p => p.CreatedByUserId), cancellationToken);
        var codes = await BarcodesForAsync(
            BarcodeObjectType.Pallet, pallets.Select(p => p.Id), cancellationToken);

        return new Page<PalletSummaryDto>(
            pallets.Select(p => ToSummary(p, names, codes)).ToList(), next, total);
    }

    /// <summary>The list's filters as SQL; the status as <see cref="PalletStatusQuery"/> asks it.</summary>
    private IQueryable<WoodenPallet> Filtered(IQueryable<WoodenPallet> pallets, PalletListFilter filter)
    {
        pallets = pallets
            .Where(p => filter.ShiftLineId == null || p.ShiftLineId == filter.ShiftLineId)
            .Where(p => filter.ProductId == null || p.ProductId == filter.ProductId)
            .Where(p => filter.ColorId == null || p.ColorId == filter.ColorId);

        if (filter.OpenOnly)
        {
            pallets = pallets.BeingBuilt();
        }
        else if (filter.Status is { } status)
        {
            pallets = pallets.WithStatus(status);
        }

        var pattern = SearchPattern.Contains(filter.Search);
        if (pattern is not null)
        {
            pallets = pallets.Where(p =>
                (p.Product != null && EF.Functions.ILike(p.Product.Name, pattern))
                || (p.Color != null && EF.Functions.ILike(p.Color.Name, pattern))
                || db.Barcodes.Any(b => b.ObjectType == BarcodeObjectType.Pallet
                                        && b.ObjectId == p.Id
                                        && b.IsActive
                                        && EF.Functions.ILike(b.Value, pattern)));
        }

        return pallets;
    }

    public async Task<Result<PalletDto>> GetPalletAsync(
        int palletId,
        CancellationToken cancellationToken = default)
    {
        var pallet = await PalletQuery().FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);

        return pallet is null
            ? PalletNotFound()
            : Result<PalletDto>.Success(await ToDtoAsync(pallet, cancellationToken));
    }

    public async Task<IReadOnlyList<AvailableBagDto>> GetAvailableBagsAsync(
        int? palletId = null,
        CancellationToken cancellationToken = default)
    {
        // An open pallet only accepts its own colour and product, so offering anything
        // else would be offering a refusal.
        var pallet = palletId is null
            ? null
            : await db.WoodenPallets.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);

        var bags = await db.ProducedBags
            .Include(b => b.Color)
            .Include(b => b.Product)
            .Include(b => b.ThermoProduction).ThenInclude(t => t.Roll)
            .Where(b => b.Status == ProducedBagStatus.Available)
            .Where(b => pallet == null || pallet.ColorId == null
                        || (b.ColorId == pallet.ColorId && b.ProductId == pallet.ProductId))
            // Oldest first: bags sit while pallets are built, and the oldest should go.
            .OrderBy(b => b.CreatedAt)
            .ThenBy(b => b.Id)
            .Take(500)
            .ToListAsync(cancellationToken);

        var codes = await BarcodesForAsync(
            BarcodeObjectType.Bag, bags.Select(b => b.Id), cancellationToken);

        return bags
            .Select(b => new AvailableBagDto(
                b.Id,
                codes.GetValueOrDefault(b.Id, string.Empty),
                b.ThermoProduction.Roll.RollCode,
                b.ColorId,
                b.Color.Name,
                b.ProductId,
                b.Product.Name,
                b.Weight,
                b.PieceCount,
                b.CreatedAt))
            .ToList();
    }

    public async Task<Result<PalletDto>> StartPalletAsync(
        StartPalletRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (!ValidOffset(request.UtcOffsetMinutes))
        {
            return Invalid(BadOffset);
        }

        var shiftLine = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .FirstOrDefaultAsync(l => l.Id == request.ShiftLineId, cancellationToken);

        if (shiftLine is null)
        {
            return Invalid("Choose a line of an open shift.", "pallet.chooseOpenShiftLine");
        }

        // Pallets are built where the bags come off (specification section 4).
        if (!shiftLine.ProductionLine.FormsBags)
        {
            return Invalid(
                $"{shiftLine.ProductionLine.Name} does not make bags, so nothing is packed "
                + "there. Choose the thermo line.",
                "pallet.lineMakesNoBags",
                shiftLine.ProductionLine.Name);
        }

        if (!ShiftWork.AcceptsWork(shiftLine.ShiftReport.Status))
        {
            return Invalid(ShiftWork.RefusalFor(shiftLine.ShiftReport));
        }

        // Its code at once, with the time it was started (section 19.42): the code is the
        // pallet's name from its first minute, on every screen, so there is never a pallet
        // on the floor known only by a number. The label is still printed when it is
        // finished, when what is on it is known.
        //
        // No wood leaves the store here. The wooden pallets go out on a packing
        // ticket from Inventory Manager - P with the rest of the line's packing (section
        // 19.38); taking one off again as the pallet starts would count each one twice.
        var pallet = new WoodenPallet
        {
            PalletNumber = await NextNumberAsync(
                ColorsDbContext.PalletNumberSequence, cancellationToken),
            ShiftLineId = shiftLine.Id,
            CreatedByUserId = userId,
            CreatedAt = timeProvider.GetUtcNow(),
            Notes = Trimmed(request.Notes),
        };

        // The pallet and its code are one act: a pallet without a code would have no name.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        db.WoodenPallets.Add(pallet);
        await db.SaveChangesAsync(cancellationToken);

        var coded = await GiveCodeAsync(pallet, request.UtcOffsetMinutes, cancellationToken);
        if (coded is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return Invalid(coded);
        }

        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(pallet.Id, cancellationToken);
    }

    public async Task<Result<PalletDto>> CancelPalletAsync(
        int palletId,
        CancelPalletRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var reason = Trimmed(request.Reason);
        if (reason is null)
        {
            return Invalid("Say why the pallet is being cancelled.", "pallet.sayWhyCancelling");
        }

        var pallet = await PalletQuery().FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);
        if (pallet is null)
        {
            return PalletNotFound();
        }

        if (pallet.CancelledAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} has already been cancelled.",
                "pallet.alreadyCancelled",
                await NameAsync(pallet.Id, cancellationToken));
        }

        if (pallet.ShippedAt is not null || pallet.CompletedAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} is finished. Take its bags off first if it "
                + "was built by mistake.",
                "pallet.finishedTakeBagsOff",
                await NameAsync(pallet.Id, cancellationToken));
        }

        // The wood only comes back if nothing was stacked on it. Once a bag is on the
        // pallet the wood is under the bags, and taking the bags off is the way back.
        if (pallet.Assignments.Any(a => a.ReversedAt is null))
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} has bags on it. Take them off before "
                + "cancelling it.",
                "pallet.hasBagsOn",
                await NameAsync(pallet.Id, cancellationToken));
        }

        // Not tied to the shift being open (section 19.40). An empty pallet changes no
        // figure of its shift — no bags, no pieces, no wood out of the store — so one
        // started by mistake and only noticed after the shift closed can still be put
        // out of the way, rather than standing on the list as "empty" for ever.

        // Nothing goes back to the store: the wood was issued on a packing ticket, and what
        // the line did not use comes back on that ticket (section 19.38).
        pallet.CancelledAt = timeProvider.GetUtcNow();
        pallet.CancelledByUserId = userId;
        pallet.CancellationReason = reason;

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(pallet.Id, cancellationToken);
    }

    public async Task<Result<PalletDto>> ClosePalletAsync(
        int palletId,
        ClosePalletRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (!ValidOffset(request.UtcOffsetMinutes))
        {
            return Invalid(BadOffset);
        }

        var pallet = await PalletQuery().FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);
        if (pallet is null)
        {
            return PalletNotFound();
        }

        // Only one being built and holding bags. An empty one is cancelled, not closed —
        // its wood goes back — and a full one is already finished.
        switch (pallet.Status)
        {
            case PalletStatus.Empty:
                return Invalid(
                    $"Pallet {await NameAsync(pallet.Id, cancellationToken)} has nothing on it. Cancel it instead.",
                    "pallet.closeEmpty",
                    await NameAsync(pallet.Id, cancellationToken));
            case PalletStatus.Opened:
                break;
            default:
                return Invalid(
                    $"Pallet {await NameAsync(pallet.Id, cancellationToken)} is not being built, so there is nothing to close.",
                    "pallet.closeNotBuilding",
                    await NameAsync(pallet.Id, cancellationToken));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        pallet.ClosedAt = timeProvider.GetUtcNow();
        pallet.ClosedByUserId = userId;
        await db.SaveChangesAsync(cancellationToken);

        // Only does anything for a pallet started before pallets were coded as they
        // started; every other one has had its code since it began (section 19.42).
        var coded = await GiveCodeAsync(pallet, request.UtcOffsetMinutes, cancellationToken);
        if (coded is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return Invalid(coded);
        }

        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(palletId, cancellationToken);
    }

    public async Task<Result<PalletDto>> ReopenPalletAsync(
        int palletId,
        CancellationToken cancellationToken = default)
    {
        var pallet = await PalletQuery().FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);
        if (pallet is null)
        {
            return PalletNotFound();
        }

        // A shipped pallet is not in the factory to take bags; its shipping is undone first.
        if (pallet.Status != PalletStatus.ClosedNotFull)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} is not closed, so it cannot be reopened.",
                "pallet.reopenNotClosed",
                await NameAsync(pallet.Id, cancellationToken));
        }

        pallet.ClosedAt = null;
        pallet.ClosedByUserId = null;
        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(palletId, cancellationToken);
    }

    public async Task<Result<PalletDto>> ScanBagAsync(
        int palletId,
        ScanBagRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var pallet = await PalletQuery().FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);
        if (pallet is null)
        {
            return PalletNotFound();
        }

        if (pallet.CancelledAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} was cancelled. Start a new one.",
                "pallet.cancelledStartNew",
                await NameAsync(pallet.Id, cancellationToken));
        }

        if (pallet.ShippedAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} has already been shipped.",
                "pallet.alreadyShipped",
                await NameAsync(pallet.Id, cancellationToken));
        }

        if (pallet.CompletedAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} is full. Start a new one for the next bag.",
                "pallet.isFull",
                await NameAsync(pallet.Id, cancellationToken));
        }

        // Put away as it was. More bags go on only once somebody reopens it on purpose.
        if (pallet.ClosedAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} is closed. Reopen it to add more bags.",
                "pallet.closedReopenFirst",
                await NameAsync(pallet.Id, cancellationToken));
        }

        if (!ValidOffset(request.UtcOffsetMinutes))
        {
            return Invalid(BadOffset);
        }

        var found = await FindBagAsync(request, cancellationToken);
        if (!found.IsSuccess)
        {
            return Invalid(found.Message ?? "Scan the bag.");
        }

        var bag = found.Value!;

        if (bag.Status != ProducedBagStatus.Available)
        {
            // Naming the pallet it is already on saves a walk down the line.
            return Invalid(await BagRefusalAsync(bag, cancellationToken));
        }

        // The rule the factory gave: an empty pallet takes the first bag's colour and
        // product; after that every bag must match both.
        if (pallet.ColorId is null)
        {
            pallet.ColorId = bag.ColorId;
            pallet.ProductId = bag.ProductId;
        }
        else if (pallet.ColorId != bag.ColorId || pallet.ProductId != bag.ProductId)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} is {pallet.Color?.Name} "
                + $"{pallet.Product?.Name}. This bag is {bag.Color.Name} {bag.Product.Name}, "
                + "so it belongs on a different pallet.",
                "pallet.bagDoesNotFit",
                await NameAsync(pallet.Id, cancellationToken),
                $"{pallet.Color?.Name} {pallet.Product?.Name}",
                $"{bag.Color.Name} {bag.Product.Name}");
        }

        var now = timeProvider.GetUtcNow();

        // Counted before the new row is tracked. EF fixes up the pallet's own
        // collection the moment the assignment is added, so counting afterwards counts
        // this bag twice and fills the pallet one bag early.
        var onIt = pallet.Assignments.Count(a => a.ReversedAt is null) + 1;

        // The shift the bag goes on in: the thermo line of the shift open now, which for a
        // pallet carried over is not the shift that started it (section 19.51). With no
        // shift open — a correction made between shifts — the pallet's own.
        var shiftLineId = await db.ShiftLines
            .Where(l => l.ShiftReport.Status == ShiftReportStatus.Open && l.ProductionLine.FormsBags)
            .Select(l => (int?)l.Id)
            .FirstOrDefaultAsync(cancellationToken) ?? pallet.ShiftLineId;

        db.BagPalletAssignments.Add(new BagPalletAssignment
        {
            ProducedBagId = bag.Id,
            WoodenPalletId = pallet.Id,
            AssignedByUserId = userId,
            AssignedAt = now,
            ShiftLineId = shiftLineId,
        });

        bag.Status = ProducedBagStatus.Assigned;

        // Capacity comes from the product this pallet took off its first bag — 15 for
        // plates, about 21 for the rest. Never a number in the code.
        var capacity = await CapacityAsync(pallet.ProductId, cancellationToken);

        if (capacity is not null && onIt >= capacity)
        {
            pallet.CompletedAt = now;
        }

        // The bag and the pallet's code are one act. A pallet started before pallets were
        // coded as they started gets its code with its next bag, from the time it was
        // started (section 19.42); every other one already has it, and this does nothing.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        var coded = await GiveCodeAsync(pallet, request.UtcOffsetMinutes, cancellationToken);
        if (coded is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return Invalid(coded);
        }

        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(palletId, cancellationToken);
    }

    public async Task<Result<PalletDto>> ReverseAssignmentAsync(
        int assignmentId,
        ReverseAssignmentRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var reason = Trimmed(request.Reason);
        if (reason is null)
        {
            return Invalid(
                "Say why the bag is coming off. It stays in the history either way.",
                "pallet.sayWhyBagComingOff");
        }

        var assignment = await db.BagPalletAssignments
            .Include(a => a.ProducedBag)
            .Include(a => a.WoodenPallet)
            .FirstOrDefaultAsync(a => a.Id == assignmentId, cancellationToken);

        if (assignment is null)
        {
            return Result<PalletDto>.Failure(ErrorCode.NotFound, "This scan does not exist.");
        }

        if (assignment.ReversedAt is not null)
        {
            return Invalid("This bag has already been taken off.", "pallet.bagAlreadyTakenOff");
        }

        // Gone already, in a partial dispatch: taking it back is the dispatch's own
        // correction, not the pallet's (section 19.47).
        if (assignment.PalletDispatchId is not null)
        {
            return Invalid(
                "This bag has been dispatched. Take back its dispatch if it did not go.",
                "pallet.bagDispatched");
        }

        if (assignment.WoodenPallet.ShippedAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(assignment.WoodenPalletId, cancellationToken)} has left the factory. "
                + "A bag cannot be taken off it now.",
                "pallet.leftTheFactory",
                await NameAsync(assignment.WoodenPalletId, cancellationToken));
        }

        assignment.ReversedByUserId = userId;
        assignment.ReversedAt = timeProvider.GetUtcNow();
        assignment.ReversalReason = reason;

        // Back in the store, ready for the right pallet. The partial unique index lets
        // it be scanned again precisely because this row is now reversed.
        assignment.ProducedBag.Status = ProducedBagStatus.Available;

        // A pallet that was full is not full any more, and one that was closed is open
        // again — the same as a full one — so it is not left closed with a gap, or with
        // nothing on it at all.
        assignment.WoodenPallet.CompletedAt = null;
        assignment.WoodenPallet.ClosedAt = null;
        assignment.WoodenPallet.ClosedByUserId = null;

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(assignment.WoodenPalletId, cancellationToken);
    }

    // ---------- helpers ----------

    public async Task<IReadOnlyList<PalletSummaryDto>> GetPalletsInStockAsync(
        CancellationToken cancellationToken = default)
    {
        var pallets = await PalletQuery()
            // Full, or closed not full and put away (section 19.21): both are stock that
            // can leave.
            .Where(p => (p.CompletedAt != null || p.ClosedAt != null)
                        && p.ShippedAt == null
                        && p.CancelledAt == null
                        && p.WrittenOffAt == null)
            // Oldest first. A pallet that has stood in the factory since March should go
            // before one finished this morning, and the man loading the lorry has no
            // other way of knowing which is which.
            .OrderBy(p => p.CompletedAt ?? p.ClosedAt)
            .ToListAsync(cancellationToken);

        var names = await UserNamesAsync(pallets.Select(p => p.CreatedByUserId), cancellationToken);
        var codes = await BarcodesForAsync(
            BarcodeObjectType.Pallet, pallets.Select(p => p.Id), cancellationToken);

        return pallets.Select(p => ToSummary(p, names, codes)).ToList();
    }

    public async Task<Result<PalletDto>> ShipPalletAsync(
        ShipPalletRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var found = await FindPalletAsync(request, cancellationToken);
        if (!found.IsSuccess || found.Value is null)
        {
            return Result<PalletDto>.Failure(
                found.ErrorCode, found.Message ?? "This pallet does not exist.");
        }

        var pallet = found.Value;

        if (pallet.CancelledAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} was cancelled. It never held anything.",
                "pallet.cancelledNeverHeld",
                await NameAsync(pallet.Id, cancellationToken));
        }

        if (pallet.ShippedAt is not null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} has already gone.",
                "pallet.alreadyGone",
                await NameAsync(pallet.Id, cancellationToken));
        }

        if (pallet.CompletedAt is null && pallet.ClosedAt is null)
        {
            // The database would refuse this anyway - ck_pallets_dates_in_order will not
            // take a shipping date without a completion or closing date. Said here in
            // words the man on the floor can act on, rather than as a constraint violation.
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} is still being built. Only a full or a closed pallet leaves.",
                "pallet.notFinished",
                await NameAsync(pallet.Id, cancellationToken));
        }

        // No open shift is required, and that is deliberate. Cancelling is shift work -
        // it happens at the machine, to a pallet being built. A pallet may stand finished
        // for weeks and leave on a Friday, so tying dispatch to an open shift would stop
        // the lorry for a reason the factory would not recognise.
        pallet.ShippedAt = timeProvider.GetUtcNow();
        pallet.ShippedByUserId = userId;

        // A pallet that ships for real is no longer a pallet that came back, so the
        // record of the earlier mistake goes. The audit log still has it.
        pallet.ShippingReversedAt = null;
        pallet.ShippingReversedByUserId = null;
        pallet.ShippingReversalReason = null;

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(pallet.Id, cancellationToken);
    }

    public async Task<Result<PalletDto>> ReverseShipmentAsync(
        int palletId,
        ReverseShipmentRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var reason = Trimmed(request.Reason);
        if (reason is null)
        {
            return Invalid("Say why the pallet is coming back.", "pallet.sayWhyComingBack");
        }

        var pallet = await PalletQuery().FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);
        if (pallet is null)
        {
            return PalletNotFound();
        }

        if (pallet.ShippedAt is null)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} has not been shipped.",
                "pallet.notShipped",
                await NameAsync(pallet.Id, cancellationToken));
        }

        // Its last bags left in a partial dispatch, which is what shipped it (section
        // 19.47). That dispatch is taken back instead, so its bags come back with it.
        var emptiedBy = await db.PalletDispatches.AnyAsync(
            d => d.WoodenPalletId == pallet.Id && d.EmptiedPallet && d.ReversedAt == null,
            cancellationToken);
        if (emptiedBy)
        {
            return Invalid(
                $"Pallet {await NameAsync(pallet.Id, cancellationToken)} went bag by bag. Take back the dispatch of its last bags instead.",
                "pallet.shippedByPartialDispatch",
                await NameAsync(pallet.Id, cancellationToken));
        }

        pallet.ShippedAt = null;
        pallet.ShippedByUserId = null;
        pallet.ShippingReversedAt = timeProvider.GetUtcNow();
        pallet.ShippingReversedByUserId = userId;
        pallet.ShippingReversalReason = reason;

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(pallet.Id, cancellationToken);
    }

    // ---------- partial dispatch (section 19.47) ----------

    public async Task<Result<PalletDto>> DispatchBagsAsync(
        int palletId,
        DispatchBagsRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var wanted = (request.ProducedBagIds ?? []).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return Invalid("Scan or tick the bags that are going.", "pallet.chooseBagsToDispatch");
        }

        var pallet = await PalletQuery().FirstOrDefaultAsync(p => p.Id == palletId, cancellationToken);
        if (pallet is null)
        {
            return PalletNotFound();
        }

        var name = await NameAsync(pallet.Id, cancellationToken);

        // The same rules as sending the whole pallet: not cancelled, not gone, finished.
        if (pallet.CancelledAt is not null)
        {
            return Invalid($"Pallet {name} was cancelled. It never held anything.", "pallet.cancelledNeverHeld", name);
        }

        if (pallet.ShippedAt is not null)
        {
            return Invalid($"Pallet {name} has already gone.", "pallet.alreadyGone", name);
        }

        if (pallet.CompletedAt is null && pallet.ClosedAt is null)
        {
            return Invalid(
                $"Pallet {name} is still being built. Only a full or a closed pallet leaves.",
                "pallet.notFinished",
                name);
        }

        var onPallet = pallet.Assignments.Where(a => a.IsOnPallet).ToList();
        var going = onPallet.Where(a => wanted.Contains(a.ProducedBagId)).ToList();

        // Every bag named must be one standing on this pallet now. A bag from another
        // pallet, or one already gone, is refused rather than quietly skipped: the man
        // counted it into the lorry.
        if (going.Count != wanted.Count)
        {
            return Invalid(
                $"A bag chosen is not on pallet {name}, or has already gone. Check the bags and try again.",
                "pallet.bagNotOnPallet",
                name);
        }

        var now = timeProvider.GetUtcNow();
        var emptied = going.Count == onPallet.Count;

        var dispatch = new PalletDispatch
        {
            WoodenPalletId = pallet.Id,
            DispatchedByUserId = userId,
            DispatchedAt = now,
            BagCount = going.Count,
            PieceCount = going.Sum(a => a.ProducedBag.PieceCount),
            Weight = going.Sum(a => a.ProducedBag.Weight),
            EmptiedPallet = emptied,
        };
        db.PalletDispatches.Add(dispatch);

        foreach (var assignment in going)
        {
            assignment.PalletDispatch = dispatch;
            assignment.ProducedBag.Status = ProducedBagStatus.Dispatched;
        }

        // The last bags gone: the pallet has nothing left on it, and leaves the stock as
        // shipped — the same as if it had gone whole.
        if (emptied)
        {
            pallet.ShippedAt = now;
            pallet.ShippedByUserId = userId;
            pallet.ShippingReversedAt = null;
            pallet.ShippingReversedByUserId = null;
            pallet.ShippingReversalReason = null;
        }

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(pallet.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<PalletDispatchDto>> GetPartialDispatchesAsync(
        int take = 10,
        CancellationToken cancellationToken = default)
    {
        var dispatches = await db.PalletDispatches
            .AsNoTracking()
            .Include(d => d.WoodenPallet).ThenInclude(p => p.Product)
            .Include(d => d.WoodenPallet).ThenInclude(p => p.Color)
            .OrderByDescending(d => d.DispatchedAt)
            .ThenByDescending(d => d.Id)
            .Take(Math.Clamp(take, 1, 100))
            .ToListAsync(cancellationToken);

        var names = await UserNamesAsync(
            dispatches.Select(d => d.DispatchedByUserId)
                .Concat(dispatches.Where(d => d.ReversedByUserId is not null).Select(d => d.ReversedByUserId!.Value)),
            cancellationToken);
        var codes = await BarcodesForAsync(
            BarcodeObjectType.Pallet, dispatches.Select(d => d.WoodenPalletId), cancellationToken);

        return dispatches
            .Select(d => new PalletDispatchDto(
                d.Id,
                d.WoodenPalletId,
                codes.GetValueOrDefault(d.WoodenPalletId, string.Empty),
                d.WoodenPallet.Product?.Name,
                d.WoodenPallet.Color?.Name,
                d.BagCount,
                d.PieceCount,
                d.Weight,
                d.EmptiedPallet,
                names.GetValueOrDefault(d.DispatchedByUserId, "—"),
                d.DispatchedAt,
                d.ReversedAt,
                d.ReversedByUserId is null ? null : names.GetValueOrDefault(d.ReversedByUserId.Value, "—"),
                d.ReversalReason))
            .ToList();
    }

    public async Task<Result<PalletDto>> ReversePartialDispatchAsync(
        int dispatchId,
        ReversePalletDispatchRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var reason = Trimmed(request.Reason);
        if (reason is null)
        {
            return Invalid("Say why the bags are coming back.", "pallet.sayWhyBagsComingBack");
        }

        var dispatch = await db.PalletDispatches
            .Include(d => d.Bags).ThenInclude(a => a.ProducedBag)
            .Include(d => d.WoodenPallet)
            .FirstOrDefaultAsync(d => d.Id == dispatchId, cancellationToken);
        if (dispatch is null)
        {
            return Result<PalletDto>.Failure(
                ErrorCode.NotFound, "This dispatch does not exist.", "pallet.dispatchNotFound");
        }

        if (dispatch.ReversedAt is not null)
        {
            return Invalid("This dispatch has already been taken back.", "pallet.dispatchAlreadyReversed");
        }

        var pallet = dispatch.WoodenPallet;

        // Gone whole since, with the rest of its bags: those bags are on the lorry with
        // the pallet, and coming back is the whole pallet's correction first.
        if (pallet.ShippedAt is not null && !dispatch.EmptiedPallet)
        {
            var name = await NameAsync(pallet.Id, cancellationToken);
            return Invalid(
                $"Pallet {name} has gone whole since. Bring the pallet back first.",
                "pallet.shippedSinceDispatch",
                name);
        }

        // The bags go back on the pallet, as they were before the dispatch.
        foreach (var assignment in dispatch.Bags)
        {
            assignment.PalletDispatchId = null;
            assignment.ProducedBag.Status = ProducedBagStatus.Assigned;
        }

        // It took the last bags, and that shipped the pallet: the pallet is back too.
        if (dispatch.EmptiedPallet)
        {
            pallet.ShippedAt = null;
            pallet.ShippedByUserId = null;
        }

        dispatch.ReversedAt = timeProvider.GetUtcNow();
        dispatch.ReversedByUserId = userId;
        dispatch.ReversalReason = reason;

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(pallet.Id, cancellationToken);
    }

    /// <summary>
    /// A pallet by its label, or by its id for the office. The same shape as finding a
    /// bag, and for the same reason: the floor scans.
    /// </summary>
    private async Task<Result<WoodenPallet>> FindPalletAsync(
        ShipPalletRequest request,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.PalletBarcode))
        {
            var scan = await barcodes.LookupAsync(
                request.PalletBarcode.Trim(), BarcodeObjectType.Pallet, cancellationToken);

            // A bag's label comes back successful, saying it is a bag. Checked here, or a
            // bag label whose id happened to match a pallet would ship the wrong thing.
            if (!scan.IsSuccess
                || scan.Value is null
                || !scan.Value.Found
                || scan.Value.ObjectType != BarcodeObjectType.Pallet.ToString())
            {
                return Result<WoodenPallet>.Failure(
                    ErrorCode.ValidationFailed,
                    scan.Value?.Message ?? scan.Message ?? "That label is not one of ours.");
            }

            var scanned = await PalletQuery()
                .FirstOrDefaultAsync(p => p.Id == scan.Value.ObjectId, cancellationToken);

            return scanned is null
                ? Result<WoodenPallet>.Failure(
                    ErrorCode.NotFound, "That label names a pallet that is no longer here.")
                : Result<WoodenPallet>.Success(scanned);
        }

        if (request.PalletId is null)
        {
            return Result<WoodenPallet>.Failure(ErrorCode.ValidationFailed, "Scan the pallet.");
        }

        var picked = await PalletQuery()
            .FirstOrDefaultAsync(p => p.Id == request.PalletId, cancellationToken);

        return picked is null
            ? Result<WoodenPallet>.Failure(ErrorCode.NotFound, "This pallet does not exist.")
            : Result<WoodenPallet>.Success(picked);
    }

    /// <summary>
    /// The scan comes first, because that is what the floor does. An id is accepted too,
    /// for the office picking off the list.
    /// </summary>
    private async Task<Result<ProducedBag>> FindBagAsync(
        ScanBagRequest request,
        CancellationToken cancellationToken)
    {
        var bags = db.ProducedBags
            .Include(b => b.Color)
            .Include(b => b.Product);

        if (!string.IsNullOrWhiteSpace(request.BagBarcode))
        {
            // Asking for a bag by name is what turns "that is a pallet, not a bag" into
            // an answer instead of a failed search.
            var scan = await barcodes.LookupAsync(
                request.BagBarcode.Trim(), BarcodeObjectType.Bag, cancellationToken);

            // A wrong kind of label comes back *successful*, carrying "that is a pallet,
            // not a bag". The type has to be checked here — without it, a pallet label
            // whose id happens to match a bag's would quietly pack the wrong thing.
            if (!scan.IsSuccess
                || scan.Value is null
                || !scan.Value.Found
                || scan.Value.ObjectType != BarcodeObjectType.Bag.ToString())
            {
                return Result<ProducedBag>.Failure(
                    ErrorCode.ValidationFailed,
                    scan.Value?.Message ?? scan.Message ?? "That label is not one of ours.");
            }

            var scanned = await bags
                .FirstOrDefaultAsync(b => b.Id == scan.Value.ObjectId, cancellationToken);

            return scanned is null
                ? Result<ProducedBag>.Failure(
                    ErrorCode.NotFound, "That label names a bag that is no longer here.")
                : Result<ProducedBag>.Success(scanned);
        }

        if (request.ProducedBagId is null)
        {
            return Result<ProducedBag>.Failure(ErrorCode.ValidationFailed, "Scan the bag.");
        }

        var picked = await bags
            .FirstOrDefaultAsync(b => b.Id == request.ProducedBagId, cancellationToken);

        return picked is null
            ? Result<ProducedBag>.Failure(ErrorCode.NotFound, "This bag does not exist.")
            : Result<ProducedBag>.Success(picked);
    }

    private async Task<string> BagRefusalAsync(ProducedBag bag, CancellationToken cancellationToken)
    {
        if (bag.Status != ProducedBagStatus.Assigned)
        {
            return BagRefusal(bag);
        }

        var palletId = await db.BagPalletAssignments
            .Where(a => a.ProducedBagId == bag.Id && a.ReversedAt == null)
            .Select(a => (int?)a.WoodenPalletId)
            .FirstOrDefaultAsync(cancellationToken);

        return palletId is null
            ? BagRefusal(bag)
            : $"This bag is already on pallet {await NameAsync(palletId.Value, cancellationToken)}.";
    }

    /// <summary>
    /// What a pallet is called in a message: its code (section 19.42). Never its number,
    /// which nobody on the floor sees. Only a pallet started before pallets were coded as
    /// they started can be without one, until its next bag gives it one.
    /// </summary>
    private async Task<string> NameAsync(int palletId, CancellationToken cancellationToken) =>
        await db.Barcodes
            .Where(b => b.ObjectType == BarcodeObjectType.Pallet && b.ObjectId == palletId && b.IsActive)
            .Select(b => b.Value)
            .FirstOrDefaultAsync(cancellationToken)
        ?? "with no code yet";

    private static string BagRefusal(ProducedBag bag) => bag.Status switch
    {
        ProducedBagStatus.Assigned => "This bag is already on a pallet.",
        ProducedBagStatus.Dispatched => "This bag has already been dispatched.",
        ProducedBagStatus.Defective => "This bag was marked defective.",
        _ => "This bag cannot go on a pallet.",
    };

    /// <summary>
    /// Gives a pallet its code — P, the day's number, the date and the time it was started
    /// (sections 19.26 and 19.42) — and returns why not, or null when it has one.
    ///
    /// Only once. A pallet keeps the code it was given, because that is the name everybody
    /// has known it by and the label stuck on it; a second code would leave it carrying a
    /// label that no longer scans. Pallets finished before this change keep the code they
    /// were given then, with the time they were finished, for the same reason.
    /// </summary>
    private async Task<string?> GiveCodeAsync(
        WoodenPallet pallet,
        int utcOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var hasCode = await db.Barcodes.AnyAsync(
            b => b.ObjectType == BarcodeObjectType.Pallet && b.ObjectId == pallet.Id && b.IsActive,
            cancellationToken);
        if (hasCode)
        {
            return null;
        }

        var local = pallet.CreatedAt.ToOffset(TimeSpan.FromMinutes(utcOffsetMinutes));
        var number = await TakePalletNumberAsync(DateOnly.FromDateTime(local.DateTime), cancellationToken);

        var barcode = await barcodes.IssueAsync(
            BarcodeObjectType.Pallet, pallet.Id, PalletCode.For(number, local), cancellationToken);

        return barcode.IsSuccess ? null : barcode.Message ?? "The pallet's label could not be printed.";
    }

    /// <summary>
    /// Takes the next number from the day's count and moves it on, in one statement. The
    /// first pallet finished in a day adds its row, starting at 1 — that is the whole of
    /// the daily reset. The row stays locked until the caller's transaction ends, so two
    /// tablets finishing pallets at once cannot both be handed 03.
    /// </summary>
    private async Task<int> TakePalletNumberAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var taken = await db.Database
            .SqlQuery<int>(
                $"""
                 INSERT INTO "PalletNumberCounters" ("Day", "NextNumber") VALUES ({day}, 2)
                 ON CONFLICT ("Day") DO UPDATE
                     SET "NextNumber" = "PalletNumberCounters"."NextNumber" + 1
                 RETURNING "NextNumber" - 1 AS "Value"
                 """)
            .ToListAsync(cancellationToken);

        return taken[0];
    }

    // The widest time zones there are, UTC-12 to UTC+14.
    private static bool ValidOffset(int minutes) => minutes is >= -12 * 60 and <= 14 * 60;

    private const string BadOffset =
        "The tablet's time zone is not one that exists. Check its clock settings.";

    private async Task<int?> CapacityAsync(int? productId, CancellationToken cancellationToken)
    {
        if (productId is null)
        {
            return null;
        }

        var capacity = await db.Products
            .Where(p => p.Id == productId)
            .Select(p => (int?)p.BagsPerPallet)
            .FirstOrDefaultAsync(cancellationToken);

        // A product with no figure set would otherwise complete the pallet on its first
        // bag. Better to leave it open and let a person close it.
        return capacity is > 0 ? capacity : null;
    }

    private async Task<int> NextNumberAsync(string sequence, CancellationToken cancellationToken)
    {
        var next = await db.Database
            .SqlQuery<int>($"SELECT nextval({sequence})::int AS \"Value\"")
            .ToListAsync(cancellationToken);

        return next[0];
    }

    private IQueryable<WoodenPallet> PalletQuery() =>
        db.WoodenPallets
            .Include(p => p.Color)
            .Include(p => p.Product)
            .Include(p => p.ShiftLine).ThenInclude(l => l.ProductionLine)
            .Include(p => p.ShiftLine).ThenInclude(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .Include(p => p.Assignments).ThenInclude(a => a.ProducedBag)
                .ThenInclude(b => b.ThermoProduction).ThenInclude(t => t.Roll)
            .Include(p => p.Assignments).ThenInclude(a => a.PalletDispatch)
            .AsSplitQuery();

    private PalletSummaryDto ToSummary(
        WoodenPallet pallet,
        Dictionary<int, string> names,
        Dictionary<int, string> codes)
    {
        // On it while here; everything that went once gone (section 19.47).
        var live = pallet.CountedBags().ToList();

        return new PalletSummaryDto(
            pallet.Id,
            pallet.PalletNumber,
            codes.GetValueOrDefault(pallet.Id, string.Empty),
            pallet.ShiftLineId,
            pallet.ShiftLine.ProductionLine.Name,
            pallet.ShiftLine.ShiftReport.Shift.Name,
            pallet.ShiftLine.ShiftReport.ProductionDate,
            pallet.ColorId,
            pallet.Color?.Name,
            pallet.ProductId,
            pallet.Product?.Name,
            pallet.Status.ToString(),
            pallet.Status is PalletStatus.Empty or PalletStatus.Opened,
            live.Count,
            live.Sum(a => a.ProducedBag.PieceCount),
            live.Sum(a => a.ProducedBag.Weight),
            pallet.Product?.BagsPerPallet is > 0 ? pallet.Product.BagsPerPallet : null,
            names.GetValueOrDefault(pallet.CreatedByUserId, "—"),
            pallet.CreatedAt,
            pallet.CompletedAt,
            pallet.ShippedAt,
            pallet.ClosedAt);
    }

    private async Task<PalletDto> ToDtoAsync(
        WoodenPallet pallet,
        CancellationToken cancellationToken)
    {
        var userIds = new List<int> { pallet.CreatedByUserId };
        if (pallet.CancelledByUserId is not null)
        {
            userIds.Add(pallet.CancelledByUserId.Value);
        }

        if (pallet.ShippedByUserId is not null)
        {
            userIds.Add(pallet.ShippedByUserId.Value);
        }

        if (pallet.ShippingReversedByUserId is not null)
        {
            userIds.Add(pallet.ShippingReversedByUserId.Value);
        }

        if (pallet.ClosedByUserId is not null)
        {
            userIds.Add(pallet.ClosedByUserId.Value);
        }

        userIds.AddRange(pallet.Assignments.Select(a => a.AssignedByUserId));
        userIds.AddRange(pallet.Assignments
            .Where(a => a.ReversedByUserId is not null)
            .Select(a => a.ReversedByUserId!.Value));

        var names = await UserNamesAsync(userIds, cancellationToken);
        var palletCodes = await BarcodesForAsync(
            BarcodeObjectType.Pallet, [pallet.Id], cancellationToken);
        var bagCodes = await BarcodesForAsync(
            BarcodeObjectType.Bag,
            pallet.Assignments.Select(a => a.ProducedBagId),
            cancellationToken);

        var summary = ToSummary(pallet, names, palletCodes);

        return new PalletDto(
            summary.Id,
            summary.PalletNumber,
            summary.Barcode,
            summary.ShiftLineId,
            summary.ProductionLineName,
            summary.ShiftName,
            summary.ProductionDate,
            summary.ColorId,
            summary.ColorName,
            summary.ProductId,
            summary.ProductName,
            summary.Status,
            summary.IsOpen,
            summary.BagCount,
            summary.PieceCount,
            summary.Weight,
            summary.Capacity,
            summary.CreatedByName,
            summary.CreatedAt,
            summary.CompletedAt,
            pallet.ShippedAt,
            pallet.ShippedByUserId is null
                ? null
                : names.GetValueOrDefault(pallet.ShippedByUserId.Value, "—"),
            pallet.ShippingReversedAt,
            pallet.ShippingReversedByUserId is null
                ? null
                : names.GetValueOrDefault(pallet.ShippingReversedByUserId.Value, "—"),
            pallet.ShippingReversalReason,
            pallet.CancelledAt,
            pallet.CancelledByUserId is null
                ? null
                : names.GetValueOrDefault(pallet.CancelledByUserId.Value, "—"),
            pallet.CancellationReason,
            pallet.ClosedAt,
            pallet.ClosedByUserId is null
                ? null
                : names.GetValueOrDefault(pallet.ClosedByUserId.Value, "—"),
            pallet.Notes,
            pallet.Assignments
                // Newest first: the scan just made is the one being checked.
                .OrderByDescending(a => a.AssignedAt)
                .ThenByDescending(a => a.Id)
                .Select(a => new PalletBagDto(
                    a.Id,
                    a.ProducedBagId,
                    bagCodes.GetValueOrDefault(a.ProducedBagId, string.Empty),
                    a.ProducedBag.ThermoProduction.Roll.RollCode,
                    a.ProducedBag.Weight,
                    a.ProducedBag.PieceCount,
                    names.GetValueOrDefault(a.AssignedByUserId, "—"),
                    a.AssignedAt,
                    a.ReversedAt is null,
                    a.ReversedByUserId is null
                        ? null
                        : names.GetValueOrDefault(a.ReversedByUserId.Value, "—"),
                    a.ReversedAt,
                    a.ReversalReason,
                    a.PalletDispatch?.DispatchedAt))
                .ToList());
    }

    private async Task<Dictionary<int, string>> UserNamesAsync(
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        return await db.Set<ApplicationUser>()
            .Where(u => wanted.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
    }

    private async Task<Dictionary<int, string>> BarcodesForAsync(
        BarcodeObjectType objectType,
        IEnumerable<int> objectIds,
        CancellationToken cancellationToken)
    {
        var wanted = objectIds.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        return await db.Barcodes
            .Where(b => b.ObjectType == objectType && wanted.Contains(b.ObjectId) && b.IsActive)
            .ToDictionaryAsync(b => b.ObjectId, b => b.Value, cancellationToken);
    }

    private async Task<Result<PalletDto>> LoadAsync(int id, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var pallet = await PalletQuery().FirstAsync(p => p.Id == id, cancellationToken);

        return Result<PalletDto>.Success(await ToDtoAsync(pallet, cancellationToken));
    }

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<PalletDto> Invalid(string message) =>
        Result<PalletDto>.Failure(ErrorCode.ValidationFailed, message);

    /// <summary>
    /// The same refusal, named so the screens can say it in Arabic.
    ///
    /// The English is still passed and still what the message is. The name is what a
    /// screen looks up; without one it falls back to the English, which is why adding
    /// these one service at a time breaks nothing in between.
    /// </summary>
    private static Result<PalletDto> Invalid(string message, string code, params string[] args) =>
        Result<PalletDto>.Failure(ErrorCode.ValidationFailed, message, code, args);

    private static Result<PalletDto> PalletNotFound() =>
        Result<PalletDto>.Failure(
            ErrorCode.NotFound, "This pallet does not exist.", "pallet.doesNotExist");
}
