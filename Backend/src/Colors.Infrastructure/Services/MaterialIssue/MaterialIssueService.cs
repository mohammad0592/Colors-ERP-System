using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Application.Features.MaterialIssue;
using Colors.Domain.Constants;
using Colors.Domain.Entities.Inventory;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Common;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.Inventory;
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
        MaterialScope scope = MaterialScope.All,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();

        var matching = Query()
            .Where(t => shiftReportId == null || t.ShiftLine.ShiftReportId == shiftReportId)
            .Where(t => !openOnly || t.Status == IssueTicketStatus.Open)
            .Where(t => scope == MaterialScope.All
                        || t.Lines.Any(l => l.Material.Category.IssuedOnTickets) == (scope == MaterialScope.RawOnly));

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
                t.Lines.Count,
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

    public async Task<Result<IssueTicketDto>> CreateAsync(
        CreateIssueTicketRequest request,
        int userId,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        if (request.Lines.Count == 0)
        {
            return Invalid("A ticket needs at least one material on it.", "issue.needsAMaterial");
        }

        if (request.Lines.Select(l => l.MaterialId).Distinct().Count() != request.Lines.Count)
        {
            return Invalid("Each material may appear once on a ticket. Add the quantities together.", "issue.materialTwiceOnTicket");
        }

        var shiftLine = await db.ShiftLines
            .Include(l => l.ProductionLine)
            .Include(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .FirstOrDefaultAsync(l => l.Id == request.ShiftLineId, cancellationToken);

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

        var materialIds = request.Lines.Select(l => l.MaterialId).ToList();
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

        // Raw material goes to the line that mixes it. Which lines those are is a tick
        // box in Master Data, not a rule about a line's name (specification section 4).
        // Packing may go to any line that packs.
        if (isRaw && !shiftLine.ProductionLine.TakesRawMaterial)
        {
            return Invalid(
                $"{shiftLine.ProductionLine.Name} does not take raw material. "
                + "Choose the extruder line.", "issue.lineTakesNoRaw", shiftLine.ProductionLine.Name);
        }

        // What each line moves the store by, and packing's count and weight (section 19.39).
        var measured = new List<(int MaterialId, Measured Figures)>();
        foreach (var line in request.Lines)
        {
            var material = materials.First(m => m.Id == line.MaterialId);
            var figures = Measure(material, isRaw, line.Quantity, line.Count, line.Weight, returning: false);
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

        var ticket = new MaterialIssueTicket
        {
            TicketNumber = await NextTicketNumberAsync(cancellationToken),
            ShiftLineId = shiftLine.Id,
            IssuedByUserId = userId,
            Status = IssueTicketStatus.Open,
            CreatedAt = timeProvider.GetUtcNow(),
            Notes = Trimmed(request.Notes),
            Lines = measured
                .Select(l => new MaterialIssueTicketLine
                {
                    MaterialId = l.MaterialId,
                    IssuedQuantity = l.Figures.Quantity,
                    ReturnedQuantity = 0m,
                    IssuedCount = l.Figures.Count,
                    IssuedWeight = l.Figures.Weight,
                })
                .ToList(),
        };

        db.MaterialIssueTickets.Add(ticket);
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

    public async Task<Result<IssueTicketDto>> RecordReturnsAsync(
        int id,
        RecordReturnsRequest request,
        int userId,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        var ticket = await Query().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        if (KindRefusal(!IsPacking(ticket), scope) is { } notYours)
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

        foreach (var back in request.Lines)
        {
            var line = ticket.Lines.FirstOrDefault(l => l.MaterialId == back.MaterialId);

            if (line is null)
            {
                return Invalid("Something came back that was never issued on this ticket.", "issue.neverIssued");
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

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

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
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        var ticket = await Query().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        if (KindRefusal(!IsPacking(ticket), scope) is { } notYours)
        {
            return notYours;
        }

        if (ticket.Status != IssueTicketStatus.Open)
        {
            return Invalid("This ticket is already closed.", "issue.alreadyClosed");
        }

        // Nothing is required to come back. A ticket that used every kilogram is
        // ordinary, and forcing a zero return would only teach people to type zeroes.
        ticket.Status = IssueTicketStatus.Closed;
        ticket.ClosedAt = timeProvider.GetUtcNow();
        ticket.ClosedByUserId = userId;

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<IssueTicketDto>> CancelAsync(
        int id,
        CancelTicketRequest request,
        int userId,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        var ticket = await Query().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (ticket is null)
        {
            return NotFound();
        }

        if (KindRefusal(!IsPacking(ticket), scope) is { } notYours)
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

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Everything still out comes back, as a return the store can see — so the ticket
        // used nothing, and every report reading it says so without knowing it was cancelled.
        foreach (var line in ticket.Lines.Where(l => l.NetUsed > 0))
        {
            var back = line.NetUsed;
            line.ReturnedQuantity = line.IssuedQuantity;
            line.ReturnedCount = line.IssuedCount;
            line.ReturnedWeight = line.IssuedWeight;

            var posted = await ledger.PostAsync(
                line.MaterialId,
                MovementTypeNames.Return,
                back,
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
            .Include(t => t.Lines).ThenInclude(l => l.Material).ThenInclude(m => m.Category);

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
    /// More of a figure back than went out. Only asked where both ends are known: a count
    /// given on the way back but never on the way out has nothing to be checked against.
    /// </summary>
    private static bool MoreBackThanOut(decimal? issued, decimal? returned, decimal? now) =>
        issued is not null && now is not null && (returned ?? 0m) + now > issued;

    /// <summary>A ticket of packing — no raw material on it (section 19.38).</summary>
    private static bool IsPacking(MaterialIssueTicket ticket) =>
        !ticket.Lines.Any(l => l.Material.Category.IssuedOnTickets);

    /// <summary>
    /// Refuses a storekeeper the other's kind of ticket: raw material is Inventory Manager
    /// - R's, packing Inventory Manager - P's, and one holding both may do either.
    /// </summary>
    private static Result<IssueTicketDto>? KindRefusal(bool isRaw, MaterialScope scope) =>
        (isRaw, scope) switch
        {
            (true, MaterialScope.PackingOnly) => Invalid(
                "This is raw material. Inventory Manager - R issues it.", "issue.rawIsR"),
            (false, MaterialScope.RawOnly) => Invalid(
                "This is packing. Inventory Manager - P issues it.", "issue.packingIsP"),
            _ => null,
        };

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

        var names = await UserNamesAsync(ids, cancellationToken);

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
                    l.Material.WeighedWhenIssued))
                .ToList(),
            ticket.CancellationReason,
            IsPacking(ticket));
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
