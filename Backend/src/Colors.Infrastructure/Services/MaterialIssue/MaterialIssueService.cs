using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Application.Features.MaterialIssue;
using Colors.Domain.Constants;
using Colors.Domain.Entities.Inventory;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Production;
using Colors.Domain.Entities.Shifts;
using Colors.Domain.Common;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.Recycler;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.MaterialIssue;

/// <summary>
/// Material issue and return. Specification sections 7 and 19.38.
///
/// Two kinds of ticket, the same steps: raw material from Inventory Manager - R, weighed
/// out and weighed back, and packing from Inventory Manager - P, counted out and counted
/// back. A ticket is one kind or the other — they come from different storekeepers, and
/// only the raw ones say anything about the mix.
///
/// The whole point is one subtraction: <c>issued − returned = actually used</c>. Both
/// ends are weighed, so neither is a memory. A shift that used more than its recipe
/// allows is then visible the next morning without anybody doing extra work.
///
/// Issuing takes the material out of the store in the same transaction as the ticket,
/// so stock is true while the shift is still running — not corrected afterwards.
/// </summary>
public class MaterialIssueService(
    ColorsDbContext db,
    StockLedger ledger,
    TimeProvider timeProvider) : IMaterialIssueService
{
    public async Task<Page<IssueTicketSummaryDto>> GetAllAsync(
        int? shiftReportId = null,
        bool openOnly = false,
        IssueScope? scope = null,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();
        var kinds = scope?.Kinds ?? MaterialScope.All;
        var operatorId = scope?.OperatorUserId;

        var matching = Query()
            .Where(t => shiftReportId == null || t.ShiftLine.ShiftReportId == shiftReportId)
            // A draft is still to be done (section 19.53), so "open" shows it too.
            .Where(t => !openOnly || t.Status == IssueTicketStatus.Open || t.Status == IssueTicketStatus.Draft)
            .Where(t => kinds == MaterialScope.All || t.IsPacking == (kinds == MaterialScope.PackingOnly))
            // An operator sees the tickets of his own line only (section 19.60).
            .Where(t => operatorId == null || t.ShiftLine.OperatorUserId == operatorId);

        var total = await matching.CountAsync(cancellationToken);

        // Newest first by ticket number, which is unique, so it is the whole cursor.
        var after = Cursor.Decode(page.After, 1)?[0];
        var (tickets, next) = await PageReader.ReadAsync(
            matching
                .Where(t => after == null || t.TicketNumber < after)
                .OrderByDescending(t => t.TicketNumber),
            page,
            t => Cursor.Encode(t.TicketNumber),
            cancellationToken);

        var names = await UserNamesAsync(tickets.Select(t => t.IssuedByUserId), cancellationToken);

        var items = tickets
            .Select(t => new IssueTicketSummaryDto(
                t.Id,
                t.TicketNumber,
                t.ShiftLineId,
                t.ShiftLine.ProductionLine.Name,
                t.ShiftLine.ShiftReport.Shift.Name,
                t.ShiftLine.ShiftReport.ProductionDate,
                t.Status.ToString(),
                t.Status == IssueTicketStatus.Open,
                names.GetValueOrDefault(t.IssuedByUserId, "—"),
                // A draft has issued nothing; the materials on it so far are its count.
                t.Status == IssueTicketStatus.Draft ? t.DraftLines.Count : t.Lines.Count,
                t.Lines.Sum(l => l.IssuedQuantity),
                t.Lines.Sum(l => l.ReturnedQuantity),
                t.CreatedAt,
                t.ClosedAt,
                IsPacking(t)))
            .ToList();

        return new Page<IssueTicketSummaryDto>(items, next, total);
    }

    public async Task<Result<IssueTicketDto>> GetAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        var ticket = await Query().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

        return ticket is null
            ? NotFound()
            : Result<IssueTicketDto>.Success(await ToDtoAsync(ticket, cancellationToken));
    }

    public Task<Result<IssueTicketDto>> CreateAsync(
        CreateIssueTicketRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default) =>
        IssueAsync(null, request.ShiftLineId, request.Notes, request.Lines, userId, scope, cancellationToken);

    /// <summary>
    /// Issuing: every check, the ticket's lines, the containers taken from and the store
    /// moved, in one transaction. A new ticket is numbered here; a draft (section 19.53)
    /// already has its number, and becomes the ticket — its typed lines replaced by what was
    /// issued.
    /// </summary>
    private async Task<Result<IssueTicketDto>> IssueAsync(
        MaterialIssueTicket? draft,
        int shiftLineId,
        string? notes,
        IReadOnlyList<IssueLineRequest> lines,
        int userId,
        IssueScope? scope,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return Invalid("A ticket needs at least one material on it.", "issue.needsAMaterial");
        }

        if (lines.Select(l => l.MaterialId).Distinct().Count() != lines.Count)
        {
            return Invalid("Each material may appear once on a ticket. Add the quantities together.", "issue.materialTwiceOnTicket");
        }

        var shiftLine = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .FirstOrDefaultAsync(l => l.Id == shiftLineId, cancellationToken);

        if (shiftLine is null)
        {
            return Invalid("Choose a line of an open shift.", "shift.chooseOpenLine");
        }

        // Material issued to a shift that is already finished could never be returned
        // against it, and its waste figure would belong to nothing.
        if (!ShiftWork.AcceptsWork(shiftLine.ShiftReport.Status))
        {
            return Invalid(ShiftWork.RefusalFor(shiftLine.ShiftReport));
        }

        if (LineRefusal(shiftLine, scope) is { } notHisLine)
        {
            return notHisLine;
        }

        var materialIds = lines.Select(l => l.MaterialId).ToList();
        var materials = await db.Materials
            .Include(m => m.Category)
            .Where(m => materialIds.Contains(m.Id) && m.IsActive)
            .ToListAsync(cancellationToken);

        if (materials.Count != materialIds.Count)
        {
            return Invalid("Every line must name an active material.", "issue.activeMaterial");
        }

        // One kind a ticket (section 19.38). Raw is whatever the category says goes on a
        // ticket for the mix — its flag, never its name — and packing is everything else.
        var raw = materials.Where(m => m.Category.IssuedOnTickets).ToList();
        if (raw.Count > 0 && raw.Count < materials.Count)
        {
            return Invalid(
                "A ticket carries raw material or packing, not both. Issue them on two tickets.",
                "issue.oneKindOnly");
        }

        var isRaw = raw.Count > 0;
        var kindRefusal = KindRefusal(isRaw, scope);
        if (kindRefusal is not null)
        {
            return kindRefusal;
        }

        // A draft was started as one kind; what goes on it is that kind (section 19.53).
        if (draft is not null && draft.IsPacking == isRaw)
        {
            return draft.IsPacking
                ? Invalid("This ticket is for packing. Raw material goes on a ticket of its own.", "issue.draftIsPacking")
                : Invalid("This ticket is for raw material. Packing goes on a ticket of its own.", "issue.draftIsRaw");
        }

        // Raw material goes to the line that mixes it. Which lines those are is a tick
        // box in Master Data, not a rule about a line's name (specification section 4).
        // Packing may go to any line that packs.
        if (isRaw && !shiftLine.ProductionLine.TakesRawMaterial)
        {
            return Invalid(
                $"{shiftLine.ProductionLine.Name} does not take raw material. "
                + "Choose the extruder line.", "issue.lineTakesNoRaw", shiftLine.ProductionLine.Name);
        }

        // Recycled material goes out in its containers, each scanned and each whole (sections
        // 19.48 and 19.82): its quantity is what is in them, never a figure typed beside them.
        var draws = new Dictionary<int, List<ContainerDrawRequest>>();
        foreach (var line in lines)
        {
            var material = materials.First(m => m.Id == line.MaterialId);
            var (refusal, taken) = await TakenAsync(material, line.Containers, cancellationToken);
            if (refusal is not null)
            {
                return refusal;
            }

            if (material.IsRecycledOutput)
            {
                draws[material.Id] = taken;
            }
        }

        // What each line moves the store by, and packing's count and weight (section 19.39).
        var measured = new List<(int MaterialId, Measured Figures)>();
        foreach (var line in lines)
        {
            var material = materials.First(m => m.Id == line.MaterialId);
            var quantity = draws.TryGetValue(material.Id, out var taken)
                ? taken.Sum(d => d.Weight)
                : line.Quantity;
            var figures = Measure(material, isRaw, quantity, line.Count, line.Weight, returning: false);
            if (figures.Refusal is not null)
            {
                return figures.Refusal;
            }

            measured.Add((material.Id, figures));
        }

        // One transaction around the whole ticket. Half a ticket issued — three
        // materials out of six, because the fourth was short — would leave the store
        // wrong and the worker holding material nothing accounts for.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var ticket = draft ?? new MaterialIssueTicket
        {
            TicketNumber = await NextTicketNumberAsync(cancellationToken),
            ShiftLineId = shiftLine.Id,
            CreatedAt = timeProvider.GetUtcNow(),
        };

        ticket.IssuedByUserId = userId;
        ticket.Status = IssueTicketStatus.Open;
        ticket.IsPacking = !isRaw;
        ticket.Notes = Trimmed(notes);
        ticket.Lines = measured
            .Select(l => new MaterialIssueTicketLine
            {
                MaterialId = l.MaterialId,
                IssuedQuantity = l.Figures.Quantity,
                ReturnedQuantity = 0m,
                IssuedCount = l.Figures.Count,
                IssuedWeight = l.Figures.Weight,
            })
            .ToList();

        if (draft is null)
        {
            db.MaterialIssueTickets.Add(ticket);
        }
        else
        {
            // What was typed is now what was issued.
            db.MaterialIssueDraftLines.RemoveRange(draft.DraftLines);
        }

        await db.SaveChangesAsync(cancellationToken);

        // Each container emptied in one statement, and only if it still holds what was just
        // read: two storekeepers scanning the same container at once cannot both take it.
        foreach (var (materialId, taken) in draws)
        {
            var ticketLine = ticket.Lines.First(l => l.MaterialId == materialId);
            foreach (var draw in taken)
            {
                if (!await TakeWholeAsync(draw, cancellationToken))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    db.ChangeTracker.Clear();
                    return ContainerChanged();
                }

                db.RecycledContainerDraws.Add(new RecycledContainerDraw
                {
                    TicketLineId = ticketLine.Id,
                    ContainerId = draw.ContainerId,
                    Weight = draw.Weight,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        foreach (var line in measured)
        {
            var material = materials.First(m => m.Id == line.MaterialId);

            var posted = await ledger.PostAsync(
                line.MaterialId,
                MovementTypeNames.Issue,
                line.Figures.Quantity,
                userId,
                $"{(isRaw ? "Ticket" : "Packing ticket")} {ticket.TicketNumber} — issued to {shiftLine.ProductionLine.Name}",
                ticket.Id,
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

        return await LoadAsync(ticket.Id, cancellationToken);
    }

    public async Task<Result<IssueTicketDto>> StartAsync(
        StartIssueTicketRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default)
    {
        if (KindRefusal(!request.IsPacking, scope) is { } notYours)
        {
            return notYours;
        }

        var shiftLine = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .FirstOrDefaultAsync(l => l.Id == request.ShiftLineId, cancellationToken);

        if (shiftLine is null)
        {
            return Invalid("Choose a line of an open shift.", "shift.chooseOpenLine");
        }

        if (!ShiftWork.AcceptsWork(shiftLine.ShiftReport.Status))
        {
            return Invalid(ShiftWork.RefusalFor(shiftLine.ShiftReport));
        }

        if (LineRefusal(shiftLine, scope) is { } notHisLine)
        {
            return notHisLine;
        }

        // Raw material goes to the line that mixes it (specification section 4).
        if (!request.IsPacking && !shiftLine.ProductionLine.TakesRawMaterial)
        {
            return Invalid(
                $"{shiftLine.ProductionLine.Name} does not take raw material. "
                + "Choose the extruder line.", "issue.lineTakesNoRaw", shiftLine.ProductionLine.Name);
        }

        // The materials picked to issue (section 19.59): each once, active, and of the
        // ticket's own kind — raw on a raw ticket, packing on a packing one.
        var chosen = (request.MaterialIds ?? []).Distinct().ToList();
        if (chosen.Count > 0)
        {
            var fitting = await db.Materials
                .Where(m => chosen.Contains(m.Id) && m.IsActive && m.Category.IssuedOnTickets == !request.IsPacking)
                .CountAsync(cancellationToken);
            if (fitting != chosen.Count)
            {
                return request.IsPacking
                    ? Invalid("This ticket is for packing. Raw material goes on a ticket of its own.", "issue.draftIsPacking")
                    : Invalid("This ticket is for raw material. Packing goes on a ticket of its own.", "issue.draftIsRaw");
            }
        }

        // Numbered now, so the paper ticket can be written while the material is weighed.
        var ticket = new MaterialIssueTicket
        {
            TicketNumber = await NextTicketNumberAsync(cancellationToken),
            ShiftLineId = shiftLine.Id,
            IssuedByUserId = userId,
            Status = IssueTicketStatus.Draft,
            IsPacking = request.IsPacking,
            CreatedAt = timeProvider.GetUtcNow(),
            Notes = Trimmed(request.Notes),
            DraftLines = chosen.Select(materialId => new MaterialIssueDraftLine { MaterialId = materialId }).ToList(),
        };

        db.MaterialIssueTickets.Add(ticket);
        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(ticket.Id, cancellationToken);
    }

    public async Task<Result<IssueTicketDto>> SaveDraftAsync(
        int id,
        SaveIssueDraftRequest request,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default)
    {
        var draft = await DraftAsync(id, scope, cancellationToken);
        if (!draft.IsSuccess)
        {
            return Result<IssueTicketDto>.Failure(draft.ErrorCode, draft.Message!, draft.MessageCode!, [.. draft.MessageArgs ?? []]);
        }

        var ticket = draft.Value!;
        // Every material on the draft, typed or not: one picked but not yet weighed stays
        // on it (section 19.59). Only issuing leaves out what has no figure.
        var lines = (request.Lines ?? []).ToList();

        if (lines.Select(l => l.MaterialId).Distinct().Count() != lines.Count)
        {
            return Invalid("Each material may appear once on a ticket. Add the quantities together.", "issue.materialTwiceOnTicket");
        }

        if (lines.Any(l => l.Quantity < 0 || l.Count is < 0 || l.Weight is < 0 || (l.Containers ?? []).Any(c => c.Weight < 0)))
        {
            return Invalid("A figure cannot be below nothing.", "issue.figureBelowZero");
        }

        // Only the ticket's own kind, as when it is issued.
        var materialIds = lines.Select(l => l.MaterialId).ToList();
        var fitting = await db.Materials
            .Where(m => materialIds.Contains(m.Id) && m.IsActive && m.Category.IssuedOnTickets == !ticket.IsPacking)
            .CountAsync(cancellationToken);
        if (fitting != materialIds.Count)
        {
            return ticket.IsPacking
                ? Invalid("This ticket is for packing. Raw material goes on a ticket of its own.", "issue.draftIsPacking")
                : Invalid("This ticket is for raw material. Packing goes on a ticket of its own.", "issue.draftIsRaw");
        }

        db.MaterialIssueDraftLines.RemoveRange(ticket.DraftLines);
        ticket.DraftLines = lines
            .Select(l => new MaterialIssueDraftLine
            {
                MaterialId = l.MaterialId,
                Quantity = l.Quantity,
                Count = l.Count,
                Weight = l.Weight,
                Containers = DraftContainers.Write(l.Containers),
            })
            .ToList();
        ticket.Notes = Trimmed(request.Notes);

        await db.SaveChangesAsync(cancellationToken);
        return await LoadAsync(ticket.Id, cancellationToken);
    }

    public async Task<Result<IssueTicketDto>> IssueDraftAsync(
        int id,
        SaveIssueDraftRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default)
    {
        var draft = await DraftAsync(id, scope, cancellationToken);
        if (!draft.IsSuccess)
        {
            return Result<IssueTicketDto>.Failure(draft.ErrorCode, draft.Message!, draft.MessageCode!, [.. draft.MessageArgs ?? []]);
        }

        var lines = (request.Lines ?? []).Where(Given).ToList();
        return await IssueAsync(
            draft.Value!, draft.Value!.ShiftLineId, request.Notes, lines, userId, scope, cancellationToken);
    }

    public async Task<Result<bool>> DeleteDraftAsync(
        int id,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default)
    {
        var draft = await DraftAsync(id, scope, cancellationToken);
        if (!draft.IsSuccess)
        {
            return Result<bool>.Failure(draft.ErrorCode, draft.Message!, draft.MessageCode!, [.. draft.MessageArgs ?? []]);
        }

        // It took nothing from the store, so there is nothing to put back; its number is
        // not used again — the sequence never hands one out twice.
        db.MaterialIssueTickets.Remove(draft.Value!);
        await db.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }

    /// <summary>A draft ticket of the person's own kind, tracked, with what is typed on it.</summary>
    private async Task<Result<MaterialIssueTicket>> DraftAsync(
        int id,
        IssueScope? scope,
        CancellationToken cancellationToken)
    {
        var ticket = await db.MaterialIssueTickets
            .Include(t => t.DraftLines)
            .Include(t => t.ShiftLine).ThenInclude(l => l.ProductionLine)
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

        if (ticket is null)
        {
            return Result<MaterialIssueTicket>.Failure(ErrorCode.NotFound, "This ticket does not exist.", "issue.notFound");
        }

        if ((KindRefusal(!ticket.IsPacking, scope) ?? LineRefusal(ticket.ShiftLine, scope)) is { } notYours)
        {
            return Result<MaterialIssueTicket>.Failure(
                ErrorCode.ValidationFailed, notYours.Message!, notYours.MessageCode!, [.. notYours.MessageArgs ?? []]);
        }

        if (ticket.Status != IssueTicketStatus.Draft)
        {
            return Result<MaterialIssueTicket>.Failure(
                ErrorCode.ValidationFailed,
                "This ticket has already been issued.",
                "issue.alreadyIssued");
        }

        return Result<MaterialIssueTicket>.Success(ticket);
    }

    /// <summary>A line with something on it: a weight, a count, or a container.</summary>
    private static bool Given(IssueLineRequest line) =>
        line.Quantity > 0 || line.Count is > 0 || line.Weight is > 0 || (line.Containers?.Count ?? 0) > 0;

    public async Task<Result<IssueTicketDto>> RecordReturnsAsync(
        int id,
        RecordReturnsRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(id, cancellationToken);

        var ticket = await Query().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        if ((KindRefusal(!IsPacking(ticket), scope) ?? LineRefusal(ticket.ShiftLine, scope)) is { } notYours)
        {
            return notYours;
        }

        if (ticket.Status != IssueTicketStatus.Open)
        {
            return Invalid("This ticket is closed. Its figures cannot change.", "issue.ticketClosed");
        }

        if (request.Lines.Count == 0)
        {
            return Invalid("Say what came back.", "issue.sayWhatCameBack");
        }

        if (request.Lines.Select(l => l.MaterialId).Distinct().Count() != request.Lines.Count)
        {
            return Invalid("Each material may appear once. Add the quantities together.", "issue.materialTwice");
        }

        var isRaw = !IsPacking(ticket);
        var measured = new List<(MaterialIssueTicketLine Line, Measured Figures)>();
        var containers = new List<(MaterialIssueTicketLine Line, IReadOnlyCollection<ContainerLeft> Left)>();

        foreach (var back in request.Lines)
        {
            var line = ticket.Lines.FirstOrDefault(l => l.MaterialId == back.MaterialId);

            if (line is null)
            {
                return Invalid("Something came back that was never issued on this ticket.", "issue.neverIssued");
            }

            // Recycled material comes back container by container (section 19.82).
            if (line.Material.IsRecycledOutput)
            {
                var left = Left(back.Containers);
                if (left.Count == 0)
                {
                    return Invalid(
                        "Say what is left in each container of recycled material that came back.",
                        "issue.sayWhatIsLeft");
                }

                if (await LeftRefusalAsync([line], left, all: false, request.UtcOffsetMinutes, cancellationToken) is { } wrong)
                {
                    return wrong;
                }

                containers.Add((line, left));
                continue;
            }

            // By the same rule as going out (section 19.39).
            var figures = Measure(line.Material, isRaw, back.Quantity, back.Count, back.Weight, returning: true);
            if (figures.Refusal is not null)
            {
                return figures.Refusal;
            }

            // Returns are cumulative — leftover comes back in more than one trip — so
            // the check is against everything already returned, not this one alone. The
            // count and the weight each too, where both ends of it were given.
            if (line.ReturnedQuantity + figures.Quantity > line.IssuedQuantity
                || MoreBackThanOut(line.IssuedCount, line.ReturnedCount, figures.Count)
                || MoreBackThanOut(line.IssuedWeight, line.ReturnedWeight, figures.Weight))
            {
                return Invalid(
                    $"{line.Material.Name}: {line.IssuedQuantity:0.###} went out and "
                    + $"{line.ReturnedQuantity:0.###} is already back. More cannot return than left.");
            }

            measured.Add((line, figures));
        }

        foreach (var (line, left) in containers)
        {
            await WeighBackAsync(ticket, line, left, userId, request.UtcOffsetMinutes, cancellationToken);
        }

        foreach (var (line, figures) in measured)
        {
            line.ReturnedQuantity += figures.Quantity;
            if (figures.Count is not null)
            {
                line.ReturnedCount = (line.ReturnedCount ?? 0m) + figures.Count;
            }

            if (figures.Weight is not null)
            {
                line.ReturnedWeight = (line.ReturnedWeight ?? 0m) + figures.Weight;
            }

            var posted = await ledger.PostAsync(
                line.MaterialId,
                MovementTypeNames.Return,
                figures.Quantity,
                userId,
                $"Ticket {ticket.TicketNumber} — leftover taken back in",
                ticket.Id,
                ticket.ShiftLine.ShiftReportId,
                cancellationToken);

            if (!posted.IsSuccess)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Invalid(posted.Message ?? "The leftover could not be returned.");
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<IssueTicketDto>> CloseAsync(
        int id,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default,
        CloseTicketRequest? containers = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(id, cancellationToken);

        var ticket = await Query().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        if ((KindRefusal(!IsPacking(ticket), scope) ?? LineRefusal(ticket.ShiftLine, scope)) is { } notYours)
        {
            return notYours;
        }

        if (ticket.Status != IssueTicketStatus.Open)
        {
            return Invalid("This ticket is already closed.", "issue.alreadyClosed");
        }

        // Except a container of recycled material (section 19.82). It went out whole, so what
        // is left in it is on no scale until somebody says: closed without asking, the ticket
        // would have used all of it, with a container half full on the floor and no label on it.
        var recycled = ticket.Lines.Where(l => l.Draws.Count > 0).ToList();
        var left = Left(containers?.Containers);
        var offset = containers?.UtcOffsetMinutes ?? 0;
        if (await LeftRefusalAsync(recycled, left, all: true, offset, cancellationToken) is { } wrong)
        {
            return wrong;
        }

        foreach (var line in recycled)
        {
            var its = left.Where(l => line.Draws.Any(d => d.ContainerId == l.ContainerId)).ToList();
            await WeighBackAsync(ticket, line, its, userId, offset, cancellationToken);
        }

        // Nothing else is required to come back. A ticket that used every kilogram is
        // ordinary, and forcing a zero return would only teach people to type zeroes.
        ticket.Status = IssueTicketStatus.Closed;
        ticket.ClosedAt = timeProvider.GetUtcNow();
        ticket.ClosedByUserId = userId;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    /// <summary>
    /// Holds the ticket for this person until they are done with it. Two tablets closing it at
    /// once, or weighing the same leftover in, would each work from the ticket as it was: the
    /// store moved twice, and a container given two labels.
    /// </summary>
    private Task LockAsync(int id, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "MaterialIssueTickets" WHERE "Id" = {id} FOR UPDATE""",
            cancellationToken);

    private static List<ContainerLeft> Left(IReadOnlyList<ContainerLeftRequest>? said) =>
        // To the gram, as the store keeps it: a finer figure would be stored as nothing.
        (said ?? [])
            .Select(c => new ContainerLeft(c.ContainerId, Math.Round(c.Weight, 3, MidpointRounding.AwayFromZero)))
            .ToList();

    /// <summary>Why what was said to be left in the containers cannot be taken, or null when it can.</summary>
    private async Task<Result<IssueTicketDto>?> LeftRefusalAsync(
        IReadOnlyCollection<MaterialIssueTicketLine> lines,
        IReadOnlyCollection<ContainerLeft> left,
        bool all,
        int utcOffsetMinutes,
        CancellationToken cancellationToken)
    {
        if (left.Count > 0 && !ContainerLabels.ValidOffset(utcOffsetMinutes))
        {
            return Invalid(ContainerLabels.BadOffset);
        }

        var draws = lines.SelectMany(l => l.Draws).OrderBy(d => d.Id).ToList();
        if (ContainersOut.WhatIsWrong(draws, left, all) is { } wrong)
        {
            var code = (await ContainerLabels.CodesAsync(db, [wrong.ContainerId], cancellationToken))
                .GetValueOrDefault(wrong.ContainerId, "—");
            return wrong.Problem switch
            {
                ContainerLeftProblem.NotOnTicket => Invalid(
                    $"Container {code} is not on this ticket.", "issue.containerNotOnTicket", code),
                ContainerLeftProblem.AlreadyBack => Invalid(
                    $"Container {code} has already been weighed back in.", "issue.containerAlreadyBack", code),
                ContainerLeftProblem.Twice => Invalid(
                    "A container is scanned once.", "issue.containerTwice"),
                ContainerLeftProblem.BelowNothing => Invalid(
                    "A figure cannot be below nothing.", "issue.figureBelowZero"),
                ContainerLeftProblem.MoreThanWentOut => Invalid(
                    $"Container {code} cannot have more left in it than went out in it.", "issue.leftMoreThanOut", code),
                _ => Invalid(
                    $"Say what is left in container {code}. Type 0 if it is empty.", "issue.sayWhatIsLeftIn", code),
            };
        }

        // A ticket from before 19.82 may have had its leftover taken back already, in a
        // container tied to none of these.
        var over = lines.FirstOrDefault(l =>
            l.ReturnedQuantity + left.Where(c => l.Draws.Any(d => d.ContainerId == c.ContainerId)).Sum(c => c.Weight)
            > l.IssuedQuantity);
        return over is null
            ? null
            : Invalid(
                $"{over.Material.Name}: more cannot have come back than went out.",
                "issue.backAboveOut",
                over.Material.Name);
    }

    /// <summary>
    /// Containers back from the extruder (section 19.82). An empty one is finished with. One
    /// with something left is the same container with a new code and a new label, holding what
    /// the scale says: the old label carries a weight that is no longer true, and is not
    /// scanned again. Checked already; call inside a transaction.
    /// </summary>
    private async Task WeighBackAsync(
        MaterialIssueTicket ticket,
        MaterialIssueTicketLine line,
        IReadOnlyCollection<ContainerLeft> left,
        int userId,
        int utcOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var codes = await ContainerLabels.CodesAsync(db, left.Select(l => l.ContainerId), cancellationToken);
        foreach (var (containerId, weight) in left)
        {
            var draw = line.Draws.First(d => d.ContainerId == containerId);
            draw.ReturnedWeight = weight;
            if (weight == 0m)
            {
                continue;
            }

            // The colour and the material the container is now: nobody is asked, because what
            // is left in it is what was in it.
            var source = draw.Container;
            var leftover = new RecycledContainer
            {
                ReturnedFromTicketId = ticket.Id,
                ColorId = source.ColorId,
                MaterialId = source.MaterialId ?? line.MaterialId,
                Weight = weight,
                RemainingWeight = weight,
                RecordedByUserId = userId,
                RecordedAt = timeProvider.GetUtcNow(),
            };
            db.RecycledContainers.Add(leftover);
            await db.SaveChangesAsync(cancellationToken);
            var code = await ContainerLabels.GiveCodeAsync(db, leftover, utcOffsetMinutes, cancellationToken);

            draw.LeftoverContainerId = leftover.Id;
            line.ReturnedQuantity += weight;

            // Coming in, so nothing can be short; anything else wrong is a fault, not a refusal.
            var posted = await ledger.PostAsync(
                leftover.MaterialId.Value,
                MovementTypeNames.Return,
                weight,
                userId,
                $"Ticket {ticket.TicketNumber} — left in container {codes.GetValueOrDefault(containerId, "—")}, now {code}",
                ticket.Id,
                ticket.ShiftLine.ShiftReportId,
                cancellationToken);
            if (!posted.IsSuccess)
            {
                throw new InvalidOperationException(posted.Message);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Empties a container onto a ticket, if it holds just what was read from it a moment ago.
    /// False when it does not: somebody else took it, or put its weight right, in between.
    /// </summary>
    private async Task<bool> TakeWholeAsync(ContainerDrawRequest draw, CancellationToken cancellationToken) =>
        await db.RecycledContainers
            .Where(c => c.Id == draw.ContainerId && c.RemainingWeight == draw.Weight)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.RemainingWeight, 0m), cancellationToken) > 0;

    private static Result<IssueTicketDto> ContainerChanged() => Invalid(
        "A container on this ticket was just taken or changed by somebody else. Scan it again.",
        "issue.containerEmptied");

    public async Task<Result<IssueTicketDto>> EditAsync(
        int id,
        EditTicketRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Two people putting the same ticket right at once: the second waits, and then works
        // from what the first made of it. Both working from the old figures would move the
        // store by the same difference twice.
        await LockAsync(id, cancellationToken);

        var ticket = await Query().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        if ((KindRefusal(!IsPacking(ticket), scope) ?? LineRefusal(ticket.ShiftLine, scope)) is { } notYours)
        {
            return notYours;
        }

        // Open only, as for cancelling: a closed ticket is in its shift's figures. A draft
        // has its own screen and has taken nothing.
        if (ticket.Status != IssueTicketStatus.Open)
        {
            return Invalid("This ticket is closed. Its figures cannot change.", "issue.ticketClosed");
        }

        var lines = request.Lines ?? [];
        if (lines.Select(l => l.MaterialId).Distinct().Count() != lines.Count)
        {
            return Invalid("Each material may appear once on a ticket. Add the quantities together.", "issue.materialTwiceOnTicket");
        }

        // Every check first, before anything moves.
        var isRaw = !IsPacking(ticket);
        var changes = new List<(MaterialIssueTicketLine Line, TicketFigures Out, TicketFigures Back,
            IReadOnlyList<ContainerDrawRequest>? Containers)>();
        foreach (var edit in lines)
        {
            var line = ticket.Lines.FirstOrDefault(l => l.MaterialId == edit.MaterialId);
            if (line is null)
            {
                return Invalid("This material is not on the ticket.", "issue.notOnTicket");
            }

            var material = line.Material;
            var held = line.Draws.ToDictionary(d => d.ContainerId, d => d.Weight);
            var (refusal, taken) = await TakenAsync(material, edit.Containers, cancellationToken, held);
            if (refusal is not null)
            {
                return refusal;
            }

            // One weighed back in has been used from, and its leftover has its own label.
            if (line.Draws.FirstOrDefault(d => d.ReturnedWeight is not null
                                               && taken.All(t => t.ContainerId != d.ContainerId)) is { } used)
            {
                var code = (await ContainerLabels.CodesAsync(db, [used.ContainerId], cancellationToken))
                    .GetValueOrDefault(used.ContainerId, "—");
                return Invalid(
                    $"Container {code} has already been weighed back in. It cannot be taken off the ticket.",
                    "issue.containerBackCannotGo",
                    code);
            }

            var quantity = material.IsRecycledOutput ? taken.Sum(c => c.Weight) : edit.Quantity;
            var goneOut = Measure(material, isRaw, quantity, edit.Count, edit.Weight, returning: false);
            if (goneOut.Refusal is not null)
            {
                return goneOut.Refusal;
            }

            var back = new TicketFigures(line.ReturnedQuantity, line.ReturnedCount, line.ReturnedWeight);
            if (edit.Back is { } said)
            {
                // Recycled material came back into a container with its own label, whose
                // weight is put right at the recycler. Changed here, the two would disagree.
                if (material.IsRecycledOutput)
                {
                    return Invalid(
                        $"What came back of {material.Name} is in a container of its own. It is not changed here.",
                        "issue.backInContainer",
                        material.Name);
                }

                if (said.Quantity < 0 || said.Count is < 0 || said.Weight is < 0)
                {
                    return Invalid("A figure cannot be below nothing.", "issue.figureBelowZero");
                }

                back = new TicketFigures(0m);
                if (said.Quantity > 0 || said.Count is > 0 || said.Weight is > 0)
                {
                    var cameBack = Measure(material, isRaw, said.Quantity, said.Count, said.Weight, returning: true);
                    if (cameBack.Refusal is not null)
                    {
                        return cameBack.Refusal;
                    }

                    back = new TicketFigures(cameBack.Quantity, cameBack.Count, cameBack.Weight);
                }
            }

            if (back.Quantity > goneOut.Quantity
                || MoreBackThanOut(goneOut.Count, null, back.Count)
                || MoreBackThanOut(goneOut.Weight, null, back.Weight))
            {
                return Invalid(
                    $"{material.Name}: more cannot have come back than went out.",
                    "issue.backAboveOut",
                    material.Name);
            }

            changes.Add((
                line,
                new TicketFigures(goneOut.Quantity, goneOut.Count, goneOut.Weight),
                back,
                material.IsRecycledOutput ? taken : null));
        }

        foreach (var (line, goneOut, back, containers) in changes)
        {
            var before = $"{line.IssuedQuantity:0.###} out, {line.ReturnedQuantity:0.###} back";
            var toStore = line.Correct(goneOut, back);

            // By material: a container whose colour was put right since is stocked as
            // another one now, and what goes back into it goes back there (section 19.72).
            var moves = new Dictionary<int, decimal> { [line.MaterialId] = toStore };
            if (containers is not null)
            {
                var moved = await MoveContainersAsync(line, containers, cancellationToken);
                if (moved is null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    db.ChangeTracker.Clear();
                    return ContainerChanged();
                }

                moves = moved;
            }

            foreach (var (materialId, change) in moves.Where(m => m.Value != 0m))
            {
                // What the ticket used less of comes back to the store and what it used more
                // of leaves it, each naming the ticket, as issuing and returning do.
                var posted = await ledger.PostAsync(
                    materialId,
                    change > 0 ? MovementTypeNames.Return : MovementTypeNames.Issue,
                    Math.Abs(change),
                    userId,
                    $"Ticket {ticket.TicketNumber} corrected — from {before} "
                    + $"to {line.IssuedQuantity:0.###} out, {line.ReturnedQuantity:0.###} back",
                    ticket.Id,
                    ticket.ShiftLine.ShiftReportId,
                    cancellationToken);

                if (!posted.IsSuccess)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    db.ChangeTracker.Clear();
                    return Invalid($"{line.Material.Name}: {posted.Message}");
                }
            }
        }

        ticket.Notes = Trimmed(request.Notes);
        ticket.EditedByUserId = userId;
        ticket.EditedAt = timeProvider.GetUtcNow();

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    /// <summary>
    /// Moves a ticket line to the containers it should have been taken from (sections 19.81 and
    /// 19.82): one taken off goes back to the store as it was, under the label it has, and one
    /// put on goes out whole. Says what that puts into the store, by material, or null when a
    /// container was changed by somebody else in between.
    /// </summary>
    private async Task<Dictionary<int, decimal>?> MoveContainersAsync(
        MaterialIssueTicketLine line,
        IReadOnlyList<ContainerDrawRequest> wanted,
        CancellationToken cancellationToken)
    {
        var moves = new Dictionary<int, decimal>();
        foreach (var draw in line.Draws.Where(d => wanted.All(w => w.ContainerId != d.ContainerId)).ToList())
        {
            var weight = draw.Weight;
            await db.RecycledContainers
                .Where(c => c.Id == draw.ContainerId)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(c => c.RemainingWeight, c => c.RemainingWeight + weight),
                    cancellationToken);
            db.RecycledContainerDraws.Remove(draw);

            var pile = draw.Container.MaterialId ?? line.MaterialId;
            moves[pile] = moves.GetValueOrDefault(pile) + weight;
        }

        foreach (var draw in wanted.Where(w => line.Draws.All(d => d.ContainerId != w.ContainerId)).ToList())
        {
            if (!await TakeWholeAsync(draw, cancellationToken))
            {
                return null;
            }

            db.RecycledContainerDraws.Add(new RecycledContainerDraw
            {
                TicketLineId = line.Id,
                ContainerId = draw.ContainerId,
                Weight = draw.Weight,
            });
            moves[line.MaterialId] = moves.GetValueOrDefault(line.MaterialId) - draw.Weight;
        }

        return moves;
    }

    public async Task<Result<IssueTicketDto>> CancelAsync(
        int id,
        CancelTicketRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(id, cancellationToken);

        // Its leftovers too, before anything is read: each is a container in the store that
        // somebody may be issuing at this moment.
        var leftovers = await db.RecycledContainerDraws
            .Where(d => d.TicketLine.TicketId == id && d.LeftoverContainerId != null)
            .Select(d => d.LeftoverContainerId!.Value)
            .OrderBy(c => c)
            .ToListAsync(cancellationToken);
        foreach (var leftover in leftovers)
        {
            await ContainerTrail.LockAsync(db, leftover, cancellationToken);
        }

        var ticket = await Query().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        if ((KindRefusal(!IsPacking(ticket), scope) ?? LineRefusal(ticket.ShiftLine, scope)) is { } notYours)
        {
            return notYours;
        }

        // Open only. A closed ticket's material has been counted as used; a mistake there
        // is corrected by adjusting the store.
        if (ticket.Status != IssueTicketStatus.Open)
        {
            return Invalid("This ticket is already closed.", "issue.alreadyClosed");
        }

        var reason = Trimmed(request.Reason);
        if (reason is null)
        {
            return Invalid("Say why the ticket is being cancelled.", "correction.reasonRequired");
        }

        // A leftover that has gone out again on another ticket: this one was used from, and
        // putting its material back now would put it into a container at the extruder.
        var trail = await ContainerTrail.ReadAsync(db, leftovers, cancellationToken);
        if (leftovers.FirstOrDefault(c => trail.GetValueOrDefault(c)?.Issued ?? false) is var again and > 0)
        {
            var code = (await ContainerLabels.CodesAsync(db, [again], cancellationToken)).GetValueOrDefault(again, "—");
            return Invalid(
                $"What was left is in container {code}, which has gone out again since. This ticket cannot be cancelled.",
                "issue.leftoverGoneOut",
                code);
        }

        // Everything still out comes back, as a return the store can see — so the ticket
        // used nothing, and every report reading it says so without knowing it was cancelled.
        foreach (var line in ticket.Lines.Where(l => l.NetUsed > 0))
        {
            var back = line.NetUsed;

            // Recycled material goes back into the containers it was taken from, the last
            // scanned first (section 19.48). One already weighed back in has a new label, and is
            // filled up under that one (section 19.82).
            // It returns to the store as the material each container is now: one whose colour
            // was corrected since, or stocked under another material, is no longer this
            // line's (section 19.72).
            var toPutBack = back;
            var into = new Dictionary<int, decimal>();
            foreach (var (draw, container, weight) in line.PutBack())
            {
                var pile = container.MaterialId ?? line.MaterialId;
                container.RemainingWeight += weight;
                if (container.Id == draw.LeftoverContainerId)
                {
                    container.Weight += weight;
                }

                draw.ReturnedWeight = (draw.ReturnedWeight ?? 0m) + weight;
                into[pile] = into.GetValueOrDefault(pile) + weight;
                toPutBack -= weight;
            }

            if (toPutBack > 0)
            {
                into[line.MaterialId] = into.GetValueOrDefault(line.MaterialId) + toPutBack;
            }

            line.ReturnedQuantity = line.IssuedQuantity;
            line.ReturnedCount = line.IssuedCount;
            line.ReturnedWeight = line.IssuedWeight;

            foreach (var (materialId, quantity) in into)
            {
                var posted = await ledger.PostAsync(
                    materialId,
                    MovementTypeNames.Return,
                    quantity,
                    userId,
                    $"Ticket {ticket.TicketNumber} cancelled: {reason}",
                    ticket.Id,
                    ticket.ShiftLine.ShiftReportId,
                    cancellationToken);

                if (!posted.IsSuccess)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    db.ChangeTracker.Clear();
                    return Invalid(posted.Message ?? "The ticket could not be cancelled.");
                }
            }
        }

        ticket.Status = IssueTicketStatus.Cancelled;
        ticket.ClosedAt = timeProvider.GetUtcNow();
        ticket.ClosedByUserId = userId;
        ticket.CancellationReason = reason;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    // ---------- helpers ----------

    private IQueryable<MaterialIssueTicket> Query() =>
        db.MaterialIssueTickets
            .Include(t => t.ShiftLine).ThenInclude(l => l.ProductionLine)
            .Include(t => t.ShiftLine).ThenInclude(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .Include(t => t.Lines).ThenInclude(l => l.Material).ThenInclude(m => m.BaseUnit)
            .Include(t => t.Lines).ThenInclude(l => l.Material).ThenInclude(m => m.Category)
            .Include(t => t.Lines).ThenInclude(l => l.Draws).ThenInclude(d => d.Container).ThenInclude(c => c.Color)
            .Include(t => t.Lines).ThenInclude(l => l.Draws).ThenInclude(d => d.LeftoverContainer)
            .Include(t => t.DraftLines)
            .AsSplitQuery();

    /// <summary>
    /// What one line moves the store by, and packing's count and weight (section 19.39),
    /// or why it cannot be taken.
    /// </summary>
    private sealed record Measured(
        decimal Quantity,
        decimal? Count,
        decimal? Weight,
        Result<IssueTicketDto>? Refusal = null);

    /// <summary>
    /// Raw material goes by its weighed quantity alone. Packing goes by two figures, one
    /// of them required: the weight for a material issued by weight — the bags — and the
    /// count for any other. The required one is what the store moves by; the other is kept
    /// beside it when given. Where the required one is not given, the plain quantity stands
    /// for it, so a screen that sends only that still works.
    /// </summary>
    private static Measured Measure(
        Material material,
        bool isRaw,
        decimal quantity,
        decimal? count,
        decimal? weight,
        bool returning)
    {
        if (isRaw)
        {
            if (quantity > 0)
            {
                return new Measured(quantity, null, null);
            }

            return new Measured(0, null, null, returning
                ? Invalid("A return must be more than nothing. Leave a material out if none came back.", "issue.returnBelowZero")
                : Invalid("Every line needs a weight.", "issue.lineNeedsWeight"));
        }

        if (count is < 0 || weight is < 0)
        {
            return new Measured(0, null, null, Invalid(
                $"{material.Name}: a count or a weight cannot be below nothing.",
                "issue.measureBelowZero",
                material.Name));
        }

        // Zero for the optional figure means it was not given.
        var givenCount = count is > 0 ? count : null;
        var givenWeight = weight is > 0 ? weight : null;

        if (material.WeighedWhenIssued)
        {
            var byWeight = givenWeight ?? (quantity > 0 ? quantity : (decimal?)null);
            return byWeight is null
                ? new Measured(0, null, null, Invalid(
                    $"{material.Name} goes by its weight. Give its weight in kg.",
                    "issue.weightRequired",
                    material.Name))
                : new Measured(byWeight.Value, givenCount, byWeight);
        }

        var byCount = givenCount ?? (quantity > 0 ? quantity : (decimal?)null);
        return byCount is null
            ? new Measured(0, null, null, Invalid(
                $"{material.Name} goes by its count. Give how many.",
                "issue.countRequired",
                material.Name))
            : new Measured(byCount.Value, byCount, givenWeight);
    }

    /// <summary>
    /// What recycled material scanned onto a ticket takes: each container, and everything that
    /// is in it now (section 19.82) — or why it cannot. Recycled material is taken only from
    /// containers; every other material is weighed out as one pile and has none.
    /// <paramref name="held"/> is what a ticket being put right has already taken from each
    /// container (section 19.81): those stay as they went out.
    /// </summary>
    private async Task<(Result<IssueTicketDto>? Refusal, List<ContainerDrawRequest> Taken)> TakenAsync(
        Material material,
        IReadOnlyList<ContainerDrawRequest>? containers,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<int, decimal>? held = null)
    {
        var scanned = containers ?? [];

        if (!material.IsRecycledOutput)
        {
            return (scanned.Count == 0
                ? null
                : Invalid($"{material.Name} is not taken from containers.", "issue.notFromContainers", material.Name), []);
        }

        if (scanned.Count == 0)
        {
            return (Invalid(
                "Recycled material is taken from its containers. Scan each container it comes from.",
                "issue.scanContainers"), []);
        }

        if (scanned.Select(d => d.ContainerId).Distinct().Count() != scanned.Count)
        {
            return (Invalid("A container is scanned once.", "issue.containerTwice"), []);
        }

        var ids = scanned.Select(d => d.ContainerId).ToList();
        var found = await db.RecycledContainers
            .Where(c => ids.Contains(c.Id) && c.ColorId != null)
            .Select(c => new { c.Id, c.RemainingWeight, c.MaterialId, Material = c.Material!.Name })
            .ToListAsync(cancellationToken);

        if (found.Count != ids.Count)
        {
            return (Invalid("A container scanned is not a container of recycled material.", "issue.unknownContainer"), []);
        }

        var codes = await ContainerLabels.CodesAsync(db, ids, cancellationToken);
        var trail = await ContainerTrail.ReadAsync(
            db, found.Where(c => c.RemainingWeight <= 0).Select(c => c.Id), cancellationToken);
        var taken = new List<ContainerDrawRequest>();
        foreach (var id in ids)
        {
            if (held is not null && held.TryGetValue(id, out var already))
            {
                // On the ticket already. Its colour may have been put right since.
                taken.Add(new ContainerDrawRequest(id, already));
                continue;
            }

            var container = found.First(c => c.Id == id);
            var code = codes.GetValueOrDefault(id, "—");

            // Nothing in it in the store, and where it is instead.
            if (container.RemainingWeight <= 0)
            {
                return (trail.GetValueOrDefault(id, Whereabouts.Nowhere).WhyNotHere(code) is { } elsewhere
                    ? Invalid(elsewhere.Message, elsewhere.Code, elsewhere.Args)
                    : Invalid($"Container {code} is empty.", "issue.containerIsEmpty", code), []);
            }

            // A black container scanned under the white recycle (section 19.72) would take
            // the weight off one material and the granules out of another.
            if (container.MaterialId != material.Id)
            {
                var itsOwn = container.Material ?? "—";
                return (Invalid(
                    $"Container {code} is {itsOwn}, not {material.Name}. Scan it under {itsOwn}.",
                    "issue.containerOtherMaterial",
                    code,
                    itsOwn,
                    material.Name), []);
            }

            taken.Add(new ContainerDrawRequest(id, container.RemainingWeight));
        }

        return (null, taken);
    }

    /// <summary>
    /// More of a figure back than went out. Only asked where both ends are known: a count
    /// given on the way back but never on the way out has nothing to be checked against.
    /// </summary>
    private static bool MoreBackThanOut(decimal? issued, decimal? returned, decimal? now) =>
        issued is not null && now is not null && (returned ?? 0m) + now > issued;

    /// <summary>A ticket of packing — no raw material on it (section 19.38).</summary>
    private static bool IsPacking(MaterialIssueTicket ticket) => ticket.IsPacking;

    /// <summary>
    /// Refuses a storekeeper the other's kind of ticket: raw material is Inventory Manager
    /// - R's, packing Inventory Manager - P's, and one holding both may do either.
    /// </summary>
    private static Result<IssueTicketDto>? KindRefusal(bool isRaw, IssueScope? scope) =>
        (isRaw, scope?.Kinds ?? MaterialScope.All) switch
        {
            // An operator's own kinds (section 19.60): the thermo operator issues packing.
            (true, MaterialScope.PackingOnly) when scope?.OperatorUserId is not null => Invalid(
                "The thermo operator issues packing only. Raw material goes to the extruder.", "issue.operatorPackingOnly"),
            (true, MaterialScope.PackingOnly) => Invalid(
                "This is raw material. Inventory Manager - R issues it.", "issue.rawIsR"),
            (false, MaterialScope.RawOnly) => Invalid(
                "This is packing. Inventory Manager - P issues it.", "issue.packingIsP"),
            _ => null,
        };

    /// <summary>
    /// Refuses an operator a line that is not his (section 19.60): he issues to the line he
    /// is set on for its shift, and handles that line's tickets only. A storekeeper and the
    /// administrator issue to any line.
    /// </summary>
    private static Result<IssueTicketDto>? LineRefusal(ShiftLine line, IssueScope? scope) =>
        scope?.OperatorUserId is { } operatorId && line.OperatorUserId != operatorId
            ? Invalid(
                $"You are not the operator set on {line.ProductionLine.Name} for this shift. "
                + "An operator issues material to his own line only.",
                "issue.notYourLine",
                line.ProductionLine.Name)
            : null;

    /// <summary>
    /// A sequence, for the same reason recipe numbers use one: a ticket the worker
    /// carries on paper must have a number nobody else was given, and a ticket
    /// abandoned mid-creation must not free its number for a different one.
    /// </summary>
    private async Task<int> NextTicketNumberAsync(CancellationToken cancellationToken)
    {
        var next = await db.Database
            .SqlQuery<int>($"SELECT nextval({ColorsDbContext.IssueTicketNumberSequence})::int AS \"Value\"")
            .ToListAsync(cancellationToken);

        return next[0];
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

    private async Task<Result<IssueTicketDto>> LoadAsync(int id, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var saved = await Query().FirstAsync(t => t.Id == id, cancellationToken);
        return Result<IssueTicketDto>.Success(await ToDtoAsync(saved, cancellationToken));
    }

    private async Task<IssueTicketDto> ToDtoAsync(
        MaterialIssueTicket ticket,
        CancellationToken cancellationToken)
    {
        var ids = new List<int> { ticket.IssuedByUserId };
        if (ticket.ClosedByUserId is not null)
        {
            ids.Add(ticket.ClosedByUserId.Value);
        }

        if (ticket.EditedByUserId is not null)
        {
            ids.Add(ticket.EditedByUserId.Value);
        }

        var names = await UserNamesAsync(ids, cancellationToken);

        // Recycled material's containers, out and back (section 19.48), each by its code.
        var leftovers = await db.RecycledContainers
            .Include(c => c.Color)
            .Where(c => c.ReturnedFromTicketId == ticket.Id)
            .OrderBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var codes = await ContainerLabels.CodesAsync(
            db,
            ticket.Lines.SelectMany(l => l.Draws).Select(d => d.ContainerId).Concat(leftovers.Select(c => c.Id)),
            cancellationToken);

        // Each under the line of its material; one that went into a material not on the
        // ticket — white out of a ticket from before 19.72 — under the recycled line there is.
        var recycledLines = ticket.Lines.Where(l => l.Material.IsRecycledOutput).OrderBy(l => l.Material.Code).ToList();
        int? LineOf(RecycledContainer leftover) =>
            (recycledLines.FirstOrDefault(l => l.MaterialId == leftover.MaterialId) ?? recycledLines.FirstOrDefault())?.Id;

        return new IssueTicketDto(
            ticket.Id,
            ticket.TicketNumber,
            ticket.ShiftLineId,
            ticket.ShiftLine.ProductionLine.Name,
            ticket.ShiftLine.ShiftReport.Shift.Name,
            ticket.ShiftLine.ShiftReport.ProductionDate,
            ticket.Status.ToString(),
            ticket.Status == IssueTicketStatus.Open,
            names.GetValueOrDefault(ticket.IssuedByUserId, "—"),
            ticket.ClosedByUserId is null ? null : names.GetValueOrDefault(ticket.ClosedByUserId.Value),
            ticket.CreatedAt,
            ticket.ClosedAt,
            ticket.Notes,
            ticket.Lines
                .OrderBy(l => l.Material.Code)
                .Select(l => new IssueTicketLineDto(
                    l.Id,
                    l.MaterialId,
                    l.Material.Code,
                    l.Material.Name,
                    l.Material.BaseUnit.Symbol,
                    l.IssuedQuantity,
                    l.ReturnedQuantity,
                    l.NetUsed,
                    l.IssuedCount,
                    l.IssuedWeight,
                    l.ReturnedCount,
                    l.ReturnedWeight,
                    l.Material.WeighedWhenIssued,
                    l.Material.IsRecycledOutput,
                    l.Material.IsRecycledOutput
                        ? l.Draws
                            .OrderBy(d => d.Id)
                            .Select(d => new TicketContainerDto(
                                d.ContainerId,
                                codes.GetValueOrDefault(d.ContainerId, "—"),
                                d.Container.Color?.Name,
                                d.Weight,
                                d.ReturnedWeight,
                                d.LeftoverContainerId,
                                d.LeftoverContainerId is null ? null : codes.GetValueOrDefault(d.LeftoverContainerId.Value)))
                            .ToList()
                        : null,
                    l.Material.IsRecycledOutput
                        ? leftovers
                            .Where(c => LineOf(c) == l.Id)
                            .Select(c => new TicketContainerDto(
                                c.Id,
                                codes.GetValueOrDefault(c.Id, "—"),
                                c.Color?.Name,
                                c.Weight))
                            .ToList()
                        : null,
                    l.Material.RecycledColorId))
                .ToList(),
            ticket.CancellationReason,
            IsPacking(ticket),
            ticket.Status == IssueTicketStatus.Draft,
            ticket.DraftLines
                .OrderBy(l => l.Id)
                .Select(l => new IssueDraftLineDto(
                    l.MaterialId, l.Quantity, l.Count, l.Weight, DraftContainers.Read(l.Containers)))
                .ToList(),
            ticket.EditedByUserId is null ? null : names.GetValueOrDefault(ticket.EditedByUserId.Value),
            ticket.EditedAt);
    }

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<IssueTicketDto> NotFound() =>
        Result<IssueTicketDto>.Failure(ErrorCode.NotFound, "This ticket does not exist.", "issue.notFound");

    private static Result<IssueTicketDto> Invalid(string message) =>
        Result<IssueTicketDto>.Failure(ErrorCode.ValidationFailed, message);

    /// <summary>The same refusal, named so the screens can say it in Arabic.</summary>
    private static Result<IssueTicketDto> Invalid(string message, string code, params string[] args) =>
        Result<IssueTicketDto>.Failure(ErrorCode.ValidationFailed, message, code, args);
}
