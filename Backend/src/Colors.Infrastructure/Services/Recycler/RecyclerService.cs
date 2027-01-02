using Colors.Application.Common.Models;
using Colors.Application.Features.Recycler;
using Colors.Domain.Common;
using Colors.Domain.Constants;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Production;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.ShiftSchedule;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Recycler;

/// <summary>
/// The recycler and its containers (specification sections 11 and 19.48).
///
/// The recycler fills containers as it runs, and each is recorded as it is filled — its
/// colour and weight — given a code and a label, and added to the store as the material of
/// its colour (section 19.72). The remaining weights of a material's containers together
/// are always the ledger's figure for it.
///
/// <b>The scrap going in is still not weighed.</b> It sits in two silos and is drawn out to
/// be ground, so there is no moment when a shift's scrap is on a scale. Nothing here
/// weighs what went in, and nothing works out a loss from it.
/// </summary>
public class RecyclerService(
    ColorsDbContext db,
    StockLedger ledger,
    TimeProvider timeProvider,
    FactoryClock clock) : IRecyclerService
{
    public async Task<RecyclerPageDto> GetAllAsync(
        int? shiftReportId = null,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        // The recycler's own: a leftover weighed back in from a ticket was not made here.
        var matching = db.RecycledContainers
            .Where(c => c.ShiftLineId != null)
            .Where(c => shiftReportId == null || c.ShiftLine!.ShiftReportId == shiftReportId);

        return await PageAsync(matching, page, cancellationToken);
    }

    public async Task<RecyclerPageDto> GetContainersAsync(
        RecycledContainerFilter filter,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        var matching = db.RecycledContainers
            // Records from before containers have no code and nothing in them: nothing
            // on the store's shelves.
            .Where(c => c.ColorId != null)
            // One a stocktake still open gave its label is not stock yet (section 19.75).
            .Where(c => c.CountedAtStocktake == null
                        || c.CountedAtStocktake.Status == StocktakeStatus.Applied);

        if (filter.InStoreOnly)
        {
            matching = matching.Where(c => c.RemainingWeight > 0);
        }

        if (filter.ColorId is not null)
        {
            matching = matching.Where(c => c.ColorId == filter.ColorId);
        }

        // The day the list shows: that of the shift it was filled on or its ticket went to, and
        // the day itself for one a stocktake labelled, which belongs to no shift.
        if (filter.From is not null)
        {
            var from = filter.From.Value;
            var start = clock.StartOf(from);
            matching = matching.Where(c => c.ShiftLine != null
                ? c.ShiftLine.ShiftReport.ProductionDate >= from
                : c.ReturnedFromTicket != null
                ? c.ReturnedFromTicket.ShiftLine.ShiftReport.ProductionDate >= from
                : c.RecordedAt >= start);
        }

        if (filter.To is not null && filter.To < DateOnly.MaxValue)
        {
            var to = filter.To.Value;
            var end = clock.StartOf(to.AddDays(1));
            matching = matching.Where(c => c.ShiftLine != null
                ? c.ShiftLine.ShiftReport.ProductionDate <= to
                : c.ReturnedFromTicket != null
                ? c.ReturnedFromTicket.ShiftLine.ShiftReport.ProductionDate <= to
                : c.RecordedAt < end);
        }

        var pattern = SearchPattern.Contains(filter.Search);
        if (pattern is not null)
        {
            matching = matching.Where(c =>
                (c.Color != null && EF.Functions.ILike(c.Color.Name, pattern))
                || db.Barcodes.Any(b => b.ObjectType == BarcodeObjectType.Container
                                        && b.ObjectId == c.Id
                                        && b.IsActive
                                        && EF.Functions.ILike(b.Value, pattern)));
        }

        return await PageAsync(matching, page, cancellationToken);
    }

    public async Task<RecycledStockDto> GetStockAsync(CancellationToken cancellationToken = default)
    {
        var byColour = await db.RecycledContainers
            .Where(c => c.RemainingWeight > 0 && c.ColorId != null)
            .GroupBy(c => new { c.ColorId, c.Color!.Name })
            .Select(g => new
            {
                g.Key.ColorId,
                g.Key.Name,
                Weight = g.Sum(c => c.RemainingWeight),
                Containers = g.Count(),
                Material = g.Max(c => c.Material!.Name),
            })
            .ToListAsync(cancellationToken);

        var rows = byColour
            .OrderByDescending(r => r.Weight)
            .Select(r => new RecycledColourStockDto(r.ColorId!.Value, r.Name, r.Weight, r.Containers, r.Material))
            .ToList();

        return new RecycledStockDto(rows.Sum(r => r.Weight), rows);
    }

    public Task<Result<RecycledContainerDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        LoadAsync(id, cancellationToken);

    public async Task<Result<RecycledContainerDto>> GetByCodeAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        var value = string.IsNullOrWhiteSpace(code) ? null : RollCode.AsBarcode(code);
        if (string.IsNullOrEmpty(value))
        {
            return Invalid("Scan a container's label, or type its code.", "recycler.scanContainer");
        }

        var found = await db.Barcodes.FirstOrDefaultAsync(b => b.Value == value, cancellationToken);
        if (found is null || found.ObjectType != BarcodeObjectType.Container)
        {
            return Result<RecycledContainerDto>.Failure(
                ErrorCode.NotFound,
                $"{value} is not a container of recycled material.",
                "recycler.notAContainer",
                value);
        }

        // A label a leftover has replaced (section 19.82): what is in the container now is under
        // the new one, and its weight is not the one printed on this.
        var scanned = await LoadAsync(found.ObjectId, cancellationToken);
        return scanned.Value is { IsEmpty: true, RelabelledAs: { } now }
            ? Invalid($"Container {value} has a new label, {now}. Use that one.", "recycler.relabelled", value, now)
            : scanned;
    }

    public async Task<Result<RecyclerDraftDto>> GetDraftAsync(
        int shiftLineId,
        CancellationToken cancellationToken = default)
    {
        var shiftLine = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .FirstOrDefaultAsync(l => l.Id == shiftLineId, cancellationToken);

        if (shiftLine is null)
        {
            return Result<RecyclerDraftDto>.Failure(
                ErrorCode.NotFound, "This line of the shift does not exist.", "shift.lineNotFound");
        }

        var containers = await Query()
            .Where(c => c.ShiftLineId == shiftLineId)
            .OrderByDescending(c => c.RecordedAt)
            .ThenByDescending(c => c.Id)
            .ToListAsync(cancellationToken);

        var piles = await db.Materials
            .Where(m => m.IsRecycledOutput && m.IsActive)
            .OrderBy(m => m.Code)
            .Select(m => new RecycledPileDto(m.RecycledColorId, m.Name))
            .ToListAsync(cancellationToken);

        return Result<RecyclerDraftDto>.Success(new RecyclerDraftDto(
            shiftLineId,
            shiftLine.ProductionLine.Name,
            shiftLine.ShiftReport.Shift.Name,
            shiftLine.ShiftReport.ProductionDate,
            piles,
            ShiftWork.AcceptsWork(shiftLine.ShiftReport.Status),
            await ToDtosAsync(containers, cancellationToken)));
    }

    public async Task<Result<RecycledContainerDto>> AddAsync(
        AddRecycledContainerRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var shiftLine = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .FirstOrDefaultAsync(l => l.Id == request.ShiftLineId, cancellationToken);

        if (shiftLine is null)
        {
            return Invalid("Choose a line of an open shift.", "shift.chooseOpenLine");
        }

        // The output is recorded where it is made (specification section 4).
        if (!shiftLine.ProductionLine.Recycles)
        {
            return Invalid(
                $"{shiftLine.ProductionLine.Name} does not recycle. Choose the recycler line.",
                "recycler.lineDoesNotRecycle",
                shiftLine.ProductionLine.Name);
        }

        if (!ShiftWork.AcceptsWork(shiftLine.ShiftReport.Status))
        {
            return Invalid(ShiftWork.RefusalFor(shiftLine.ShiftReport));
        }

        // A container of nothing is not a record of anything (specification section 11).
        if (request.Weight <= 0)
        {
            return Invalid("Weigh the container.", "recycler.weighContainer");
        }

        var colour = await ActiveColourAsync(request.ColorId, cancellationToken);
        if (colour is null)
        {
            return Invalid("Choose the colour of what is in the container.", "recycler.chooseColour");
        }

        if (!ContainerLabels.ValidOffset(request.UtcOffsetMinutes))
        {
            return Invalid(ContainerLabels.BadOffset);
        }

        var material = await RecycledPiles.ForColourAsync(db, colour.Id, cancellationToken);

        // The container, its code and the stock it adds are one act. A container saved
        // without its movement would claim material the store never received.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var container = new RecycledContainer
        {
            ShiftLineId = shiftLine.Id,
            ColorId = colour.Id,
            MaterialId = material?.Id,
            Weight = request.Weight,
            RemainingWeight = request.Weight,
            RecordedByUserId = userId,
            RecordedAt = timeProvider.GetUtcNow(),
            Notes = Trimmed(request.Notes),
        };

        db.RecycledContainers.Add(container);
        await db.SaveChangesAsync(cancellationToken);

        var code = await ContainerLabels.GiveCodeAsync(
            db, container, request.UtcOffsetMinutes, cancellationToken);

        if (material is not null)
        {
            var posted = await ledger.PostAsync(
                material.Id,
                MovementTypeNames.ProductionOutput,
                request.Weight,
                userId,
                $"Container {code}, {colour.Name} — recycled on {shiftLine.ProductionLine.Name}, "
                + $"shift {shiftLine.ShiftReport.Shift.Name} "
                + $"{shiftLine.ShiftReport.ProductionDate:dd/MM/yyyy}",
                null,
                shiftLine.ShiftReportId,
                cancellationToken);

            if (!posted.IsSuccess)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Invalid($"{material.Name}: {posted.Message}");
            }
        }

        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(container.Id, cancellationToken);
    }

    public async Task<Result<RecycledContainerDto>> UpdateAsync(
        int id,
        UpdateRecycledContainerRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // A leftover's ticket is put right with it (below), so it is held first, in the order
        // the ticket's own screen takes the two.
        var ticketId = await db.RecycledContainerDraws
            .Where(d => d.LeftoverContainerId == id)
            .Select(d => (int?)d.TicketLine.TicketId)
            .FirstOrDefaultAsync(cancellationToken);
        if (ticketId is not null)
        {
            await db.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM "MaterialIssueTickets" WHERE "Id" = {ticketId} FOR UPDATE""",
                cancellationToken);
        }

        await ContainerTrail.LockAsync(db, id, cancellationToken);

        var container = await Query().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (container is null)
        {
            return Result<RecycledContainerDto>.Failure(
                ErrorCode.NotFound, "This container does not exist.", "recycler.containerNotFound");
        }

        // Recorded before containers: one figure for a whole shift, with no label to put
        // right and nothing left of it in the store.
        if (container.ColorId is null)
        {
            return Invalid(
                "This was recorded before containers, as one figure for the shift. It cannot be corrected here.",
                "recycler.beforeContainers");
        }

        // Its weight is still being counted, on the Stocktaking screen (section 19.75).
        if (container.CountedAtStocktake is { Status: StocktakeStatus.Counting })
        {
            return Invalid(
                "This container is being counted in a stocktake. Change its weight there.",
                "recycler.stillCounting");
        }

        if (request.Weight <= 0)
        {
            return Invalid("Weigh the container.", "recycler.weighContainer");
        }

        var codes = await ContainerLabels.CodesAsync(db, [container.Id], cancellationToken);
        var code = codes.GetValueOrDefault(container.Id, "—");

        // Nothing of it is in the store (section 19.82). At the extruder, or standing under a
        // new label, it is put right there. Used up, a weight put right would be added to the
        // store as material nobody has: 30 kg corrected to 32 left 2 kg in an empty container.
        if (container.RemainingWeight <= 0)
        {
            var where = (await ContainerTrail.ReadAsync(db, [container.Id], cancellationToken))
                .GetValueOrDefault(container.Id, Whereabouts.Nowhere);
            if (where.WhyNotHere(code) is { } elsewhere)
            {
                return Invalid(elsewhere.Message, elsewhere.Code, elsewhere.Args);
            }

            if (where.Issued && request.Weight != container.Weight)
            {
                return Invalid(
                    $"Everything in container {code} has been used. Its weight cannot change now.",
                    "recycler.usedUp",
                    code);
            }
        }

        // What has been issued out of it has gone to the extruder; the store cannot give
        // back material it no longer holds. The same for what a stocktake did not find.
        var gone = container.Weight - container.RemainingWeight;
        if (request.Weight < gone && container.StocktakeChange != 0)
        {
            return Invalid(
                $"{gone:0.###} kg of this container was issued or taken off at a stocktake. Its weight cannot be less.",
                "recycler.belowCounted",
                gone.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        }

        if (request.Weight < container.Taken)
        {
            return Invalid(
                $"{container.Taken:0.###} kg has already been issued out of this container. Its weight cannot be less.",
                "recycler.belowTaken",
                container.Taken.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        }

        var colour = await ActiveColourAsync(request.ColorId, cancellationToken);
        if (colour is null)
        {
            return Invalid("Choose the colour of what is in the container.", "recycler.chooseColour");
        }

        var difference = request.Weight - container.Weight;
        var notes = Trimmed(request.Notes);

        if (difference == 0 && colour.Id == container.ColorId && notes == container.Notes)
        {
            return Invalid("Nothing has changed.", "recycler.nothingChanged");
        }

        // Another colour may be another material (section 19.72).
        var from = container.Material;
        var to = colour.Id == container.ColorId
            ? from
            : await RecycledPiles.ForColourAsync(db, colour.Id, cancellationToken);

        // What was left in a container a ticket took is also what that ticket did not use, so
        // the two are put right together. Changed here alone, the ticket would go on saying a
        // figure that no scale ever showed.
        var draw = difference == 0
            ? null
            : await db.RecycledContainerDraws
                .Include(d => d.TicketLine)
                .FirstOrDefaultAsync(
                    d => d.LeftoverContainerId == container.Id
                         && d.TicketLine.Ticket.Status != IssueTicketStatus.Cancelled,
                    cancellationToken);
        if (draw is not null)
        {
            var left = (draw.ReturnedWeight ?? 0m) + difference;
            var back = draw.TicketLine.ReturnedQuantity + difference;
            if (left < 0 || left > draw.Weight || back < 0 || back > draw.TicketLine.IssuedQuantity)
            {
                return Invalid(
                    $"Only {draw.Weight:0.###} kg went out in this container. More cannot have been left in it.",
                    "recycler.leftMoreThanOut",
                    draw.Weight.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            }

            draw.ReturnedWeight = left;
            draw.TicketLine.ReturnedQuantity = back;
        }

        // The store moves by the difference, as an adjustment with the reason written on
        // it, so the ledger says why recycled material appeared or went. Where the colour
        // makes it another material, what is in it leaves the one and goes into the other —
        // what was already issued out of it went out as what it was called then.
        List<(Material Pile, decimal Change, string Reason)> moves = [];
        if (from?.Id == to?.Id)
        {
            if (from is not null)
            {
                moves.Add((from, difference, $"Container {code} corrected from {container.Weight:0.###} kg to {request.Weight:0.###} kg"));
            }
        }
        else
        {
            var reason = $"Container {code} corrected from {container.Color?.Name} to {colour.Name}";
            if (from is not null)
            {
                moves.Add((from, -container.RemainingWeight, reason));
            }

            if (to is not null)
            {
                moves.Add((to, container.RemainingWeight + difference, reason));
            }
        }

        foreach (var (pile, change, reason) in moves.Where(m => m.Change != 0))
        {
            var posted = await ledger.PostAsync(
                pile.Id,
                change > 0 ? MovementTypeNames.AdjustmentIn : MovementTypeNames.AdjustmentOut,
                Math.Abs(change),
                userId,
                reason,
                null,
                container.ShiftLine?.ShiftReportId ?? container.ReturnedFromTicket?.ShiftLine.ShiftReportId,
                cancellationToken);

            if (!posted.IsSuccess)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Invalid($"{pile.Name}: {posted.Message}");
            }
        }

        container.Weight = request.Weight;
        container.RemainingWeight += difference;
        container.ColorId = colour.Id;
        container.MaterialId = to?.Id;
        container.Notes = notes;
        container.EditedByUserId = userId;
        container.EditedAt = timeProvider.GetUtcNow();

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(container.Id, cancellationToken);
    }

    // ---------- helpers ----------

    private async Task<RecyclerPageDto> PageAsync(
        IQueryable<RecycledContainer> matching,
        PageRequest? page,
        CancellationToken cancellationToken)
    {
        page ??= new PageRequest();

        var total = await matching.CountAsync(cancellationToken);
        var totalWeight = await matching.SumAsync(c => (decimal?)c.Weight, cancellationToken) ?? 0m;

        // Newest first, the id breaking a tie between two made in the same moment.
        var after = Cursor.Decode(page.After, 2);
        var afterAt = after is null ? (DateTimeOffset?)null : Cursor.Moment(after[0]);
        var afterId = after?[1] ?? 0;

        var ids = matching.Select(c => c.Id);
        var (rows, next) = await PageReader.ReadAsync(
            Query()
                .Where(c => ids.Contains(c.Id))
                .Where(c => afterAt == null
                            || c.RecordedAt < afterAt
                            || (c.RecordedAt == afterAt && c.Id < afterId))
                .OrderByDescending(c => c.RecordedAt)
                .ThenByDescending(c => c.Id),
            page,
            c => Cursor.Encode(Cursor.Of(c.RecordedAt), c.Id),
            cancellationToken);

        return new RecyclerPageDto(
            await ToDtosAsync(rows, cancellationToken), next, total, totalWeight);
    }

    private Task<Color?> ActiveColourAsync(int colorId, CancellationToken cancellationToken) =>
        db.Colors.FirstOrDefaultAsync(c => c.Id == colorId && c.IsActive, cancellationToken);

    private IQueryable<RecycledContainer> Query() =>
        db.RecycledContainers
            .Include(c => c.Color)
            .Include(c => c.Material)
            .Include(c => c.ShiftLine).ThenInclude(l => l!.ProductionLine)
            .Include(c => c.ShiftLine).ThenInclude(l => l!.ShiftReport).ThenInclude(r => r.Shift)
            .Include(c => c.ReturnedFromTicket).ThenInclude(t => t!.ShiftLine).ThenInclude(l => l.ProductionLine)
            .Include(c => c.ReturnedFromTicket).ThenInclude(t => t!.ShiftLine).ThenInclude(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .Include(c => c.CountedAtStocktake)
            .AsSplitQuery();

    private async Task<List<RecycledContainerDto>> ToDtosAsync(
        IReadOnlyCollection<RecycledContainer> containers,
        CancellationToken cancellationToken)
    {
        var userIds = containers.Select(c => c.RecordedByUserId)
            .Concat(containers.Where(c => c.EditedByUserId != null).Select(c => c.EditedByUserId!.Value));
        var names = await UserNamesAsync(userIds, cancellationToken);
        var codes = await ContainerLabels.CodesAsync(db, containers.Select(c => c.Id), cancellationToken);
        var trail = await ContainerTrail.ReadAsync(db, containers.Select(c => c.Id), cancellationToken);

        return containers
            .Select(c => ToDto(c, names, codes, trail.GetValueOrDefault(c.Id, Whereabouts.Nowhere)))
            .ToList();
    }

    internal static RecycledContainerDto ToDto(
        RecycledContainer c,
        Dictionary<int, string> names,
        Dictionary<int, string> codes,
        Whereabouts where)
    {
        // Where it was made: the recycler's line, or the line its ticket went to. Neither for
        // one a stocktake gave its label (section 19.75), which names the stocktake instead.
        var line = c.ShiftLine ?? c.ReturnedFromTicket?.ShiftLine;
        var code = codes.GetValueOrDefault(c.Id);

        return new RecycledContainerDto(
            c.Id,
            code,
            c.ColorId,
            c.Color?.Name,
            c.Weight,
            c.RemainingWeight,
            c.RemainingWeight <= 0,
            c.ReturnedFromTicketId is not null,
            c.ShiftLineId,
            line?.ProductionLine.Name ?? "Stocktaking",
            line?.ShiftReport.Shift.Name ?? $"Stocktake {c.CountedAtStocktake?.Number}",
            line?.ShiftReport.ProductionDate
                ?? ContainerCode.DayOf(code)
                ?? DateOnly.FromDateTime(c.RecordedAt.UtcDateTime),
            c.ReturnedFromTicket?.TicketNumber,
            names.GetValueOrDefault(c.RecordedByUserId, "—"),
            c.RecordedAt,
            c.Notes,
            c.EditedByUserId is null ? null : names.GetValueOrDefault(c.EditedByUserId.Value, "—"),
            c.EditedAt,
            c.MaterialId,
            c.Material?.Name,
            c.CountedAtStocktake?.Number,
            c.StocktakeChange,
            // Only where nothing of it is in the store: tickets from before 19.82 took part of a
            // container and left the rest in it, and that rest is still under its own label.
            c.RemainingWeight <= 0 ? where.OutOnTicket : null,
            c.RemainingWeight <= 0 ? where.RelabelledAs : null,
            where.CameFrom);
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

    private async Task<Result<RecycledContainerDto>> LoadAsync(
        int id,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var container = await Query().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (container is null)
        {
            return Result<RecycledContainerDto>.Failure(
                ErrorCode.NotFound, "This container does not exist.", "recycler.containerNotFound");
        }

        var dtos = await ToDtosAsync([container], cancellationToken);
        return Result<RecycledContainerDto>.Success(dtos[0]);
    }

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<RecycledContainerDto> Invalid(string message) =>
        Result<RecycledContainerDto>.Failure(ErrorCode.ValidationFailed, message);

    /// <summary>The same refusal, named so the screens can say it in Arabic.</summary>
    private static Result<RecycledContainerDto> Invalid(string message, string code, params string[] args) =>
        Result<RecycledContainerDto>.Failure(ErrorCode.ValidationFailed, message, code, args);
}
