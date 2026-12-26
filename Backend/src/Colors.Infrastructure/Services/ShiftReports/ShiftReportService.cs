using System.Globalization;
using Colors.Application.Common.Models;
using Colors.Application.Features.ShiftReports;
using Colors.Domain.Common;
using Colors.Domain.Constants;
using Colors.Domain.Entities.Barcodes;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Production;
using Colors.Domain.Entities.Shifts;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Colors.Infrastructure.Services.ShiftReports;

/// <summary>
/// Shift reports. Specification section 2.
///
/// One shift per date, with the lines that ran hanging underneath. The rule that
/// matters: a closed shift accepts nothing further. That is what makes "did every
/// shift get its readings?" a question with an answer, and it is why reopening is an
/// administrator's decision with a reason attached.
/// </summary>
public class ShiftReportService(
    ColorsDbContext db,
    TimeProvider timeProvider,
    ILogger<ShiftReportService> logger) : IShiftReportService
{
    public async Task<IReadOnlyList<ShiftReportSummaryDto>> GetAllAsync(
        int? productionLineId = null,
        bool openOnly = false,
        CancellationToken cancellationToken = default)
    {
        var reports = await Filtered(Query(), productionLineId, openOnly)
            .OrderByDescending(r => r.ProductionDate)
            .ThenBy(r => r.Shift.StartTime)
            .ThenBy(r => r.Id)
            .Take(200)
            .ToListAsync(cancellationToken);

        return await SummariesAsync(reports, cancellationToken);
    }

    public async Task<Page<ShiftReportSummaryDto>> GetPageAsync(
        int? productionLineId = null,
        bool openOnly = false,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();

        var matching = Filtered(db.ShiftReports, productionLineId, openOnly);
        var total = await matching.CountAsync(cancellationToken);

        // Newest day first and, within a day, the shifts in the order they run — the id
        // settles two reports of the same shift on the same day. All three are the cursor.
        var after = Cursor.Decode(page.After, 3);
        var afterDay = after is null ? (DateOnly?)null : DateOnly.FromDayNumber((int)after[0]);
        var afterStart = after is null ? TimeOnly.MinValue : new TimeOnly(after[1]);
        var afterId = after?[2] ?? 0;

        // The page is chosen on the bare table, and only its own shifts are loaded whole.
        var (keys, next) = await PageReader.ReadAsync(
            matching
                .Where(r => afterDay == null
                            || r.ProductionDate < afterDay
                            || (r.ProductionDate == afterDay
                                && (r.Shift.StartTime > afterStart
                                    || (r.Shift.StartTime == afterStart && r.Id > afterId))))
                .OrderByDescending(r => r.ProductionDate)
                .ThenBy(r => r.Shift.StartTime)
                .ThenBy(r => r.Id)
                .Select(r => new { r.Id, r.ProductionDate, r.Shift.StartTime }),
            page,
            r => Cursor.Encode(r.ProductionDate.DayNumber, r.StartTime.Ticks, r.Id),
            cancellationToken);

        var ids = keys.Select(k => k.Id).ToList();
        var order = ids.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        var reports = (await Query().Where(r => ids.Contains(r.Id)).ToListAsync(cancellationToken))
            .OrderBy(r => order[r.Id])
            .ToList();

        return new Page<ShiftReportSummaryDto>(
            await SummariesAsync(reports, cancellationToken), next, total);
    }

    private static IQueryable<ShiftReport> Filtered(
        IQueryable<ShiftReport> reports,
        int? productionLineId,
        bool openOnly) =>
        reports
            .Where(r => productionLineId == null
                        || r.Lines.Any(l => l.ProductionLineId == productionLineId))
            .Where(r => !openOnly || r.Status == ShiftReportStatus.Open);

    private async Task<IReadOnlyList<ShiftReportSummaryDto>> SummariesAsync(
        List<ShiftReport> reports,
        CancellationToken cancellationToken)
    {
        var names = await UserNamesAsync(
            reports.Where(r => r.SupervisorUserId is not null).Select(r => r.SupervisorUserId!.Value),
            cancellationToken);

        return reports
            .Select(r => new ShiftReportSummaryDto(
                r.Id,
                r.ProductionDate,
                r.ShiftId,
                r.Shift.Name,
                r.Status.ToString(),
                r.Status == ShiftReportStatus.Open,
                r.Status != ShiftReportStatus.Closed,
                r.SupervisorUserId is null ? null : names.GetValueOrDefault(r.SupervisorUserId.Value),
                OrderedLines(r).Select(l => l.ProductionLine.Name).ToList(),
                r.Lines.Count,
                r.Lines.Sum(l => l.Workers.Count),
                r.ElectricityUsed,
                r.OpenedAt,
                r.ClosedAt))
            .ToList();
    }

    public async Task<Result<ShiftReportDto>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

        return report is null
            ? NotFound()
            : Result<ShiftReportDto>.Success(await ToDtoAsync(report, cancellationToken));
    }

    public async Task<Result<ShiftReportDto>> OpenAsync(
        OpenShiftReportRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        // The warehouse is being counted (section 19.66): it is counted between shifts, so
        // no shift opens until the stocktake is applied or cancelled.
        var counting = await db.Stocktakes
            .Where(s => s.Status == StocktakeStatus.Counting)
            .Select(s => (int?)s.Number)
            .FirstOrDefaultAsync(cancellationToken);
        if (counting is { } number)
        {
            return Invalid(
                $"Stocktake {number} is being counted. Apply or cancel it before opening a shift.",
                "shift.stocktakeCounting",
                number.ToString(CultureInfo.InvariantCulture));
        }

        if (!await db.Shifts.AnyAsync(s => s.Id == request.ShiftId && s.IsActive, cancellationToken))
        {
            return Invalid("Choose an active shift.", "shift.chooseActiveShift");
        }

        var lineIds = request.ProductionLineIds.Distinct().ToList();
        if (lineIds.Count == 0)
        {
            return Invalid("Choose at least one line that is running this shift.", "shift.chooseALine");
        }

        var chosenLines = await db.ProductionLines
            .Where(l => lineIds.Contains(l.Id) && l.IsActive)
            .ToListAsync(cancellationToken);

        if (chosenLines.Count != lineIds.Count)
        {
            return Invalid("Every line must be an active production line.", "shift.activeLine");
        }

        // A starting shift is the extruder's: it is the roll numbers that start again.
        var extruder = chosenLines.FirstOrDefault(l => l.MakesRolls);
        if (request.ExtruderStartingShift && extruder is null)
        {
            return Invalid(
                "A starting shift starts the extruder's roll numbers again, so the extruder must be one of the lines.",
                "shift.startingNeedsExtruder");
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        if (request.ProductionDate > today.AddDays(1))
        {
            return Invalid("A shift cannot be opened more than a day ahead.", "shift.tooFarAhead");
        }

        // Opening the same shift twice would split one day's production across two
        // records, so the second attempt is refused rather than silently allowed.
        var existing = await Query().FirstOrDefaultAsync(
            r => r.ProductionDate == request.ProductionDate && r.ShiftId == request.ShiftId,
            cancellationToken);

        if (existing is not null)
        {
            return Invalid(
                $"Shift {existing.Shift.Name} on {existing.ProductionDate:dd/MM/yyyy} is already "
                + $"{existing.Status.ToString().ToLowerInvariant()}. Add a line to it instead of "
                + "opening a second shift.");
        }

        // The factory cannot work two shifts at once — the men on A go home before the
        // men on B arrive. With two open there is nothing to say which shift a roll
        // belongs to, and once it is recorded against the wrong one the figures for
        // both are wrong (specification section 2).
        var alreadyOpen = await StillOpenAsync(cancellationToken);
        if (alreadyOpen is not null)
        {
            return Invalid(AlreadyOpenMessage(alreadyOpen));
        }

        var report = new ShiftReport
        {
            ProductionDate = request.ProductionDate,
            ShiftId = request.ShiftId,
            Status = ShiftReportStatus.Open,
            SupervisorUserId = request.SupervisorUserId,
            OpenedByUserId = userId,
            OpenedAt = timeProvider.GetUtcNow(),
            Lines = lineIds
                .Select(lineId => new ShiftLine
                {
                    ProductionLineId = lineId,
                    IsStartingShift = request.ExtruderStartingShift && lineId == extruder?.Id,
                })
                .ToList(),
        };

        db.Set<ShiftReport>().Add(report);

        // The extruder's starting shift: the roll numbers start again at 01 (section
        // 19.16). Saved with the shift, so the two cannot come apart — a shift that fails
        // to open leaves the count where it was. No roll can be logged meanwhile, since
        // rolls need an open shift and this is refused while another is open.
        if (request.ExtruderStartingShift)
        {
            var counter = await db.RollNumberCounters.FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);
            if (counter is null)
            {
                counter = new RollNumberCounter { Id = 1 };
                db.RollNumberCounters.Add(counter);
            }

            counter.NextNumber = 1;
            counter.LastResetAt = report.OpenedAt;
            counter.LastResetByUserId = userId;
        }

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(report.Id, cancellationToken);
    }

    public async Task<Result<ShiftReportDto>> UpdateAsync(
        int id,
        UpdateShiftReportRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (report.Status == ShiftReportStatus.Closed)
        {
            return ClosedShift();
        }

        if (request.ElectricityStartMeter is not null
            && request.ElectricityEndMeter is not null
            && request.ElectricityEndMeter < request.ElectricityStartMeter)
        {
            // A meter that rolled over or was replaced is the usual cause. It needs a
            // human decision, not a negative number quietly entering the reports.
            return Invalid(
                "The end meter is below the start meter. Check the readings — if the meter "
                + "rolled over or was replaced, record it in the shift's notes.", "shift.meterWentBackwards");
        }

        report.SupervisorUserId = request.SupervisorUserId;
        RecordMeters(report, request.ElectricityStartMeter, request.ElectricityEndMeter, userId);
        report.Notes = Trimmed(request.Notes);

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<ShiftReportDto>> AddLineAsync(
        int id,
        AddShiftLineRequest request,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (report.Status == ShiftReportStatus.Closed)
        {
            return ClosedShift();
        }

        if (report.Lines.Any(l => l.ProductionLineId == request.ProductionLineId))
        {
            return Invalid("That line is already on this shift.", "shift.lineAlreadyOn");
        }

        if (!await db.ProductionLines.AnyAsync(
                l => l.Id == request.ProductionLineId && l.IsActive,
                cancellationToken))
        {
            return Invalid("Choose an active production line.", "shift.chooseActiveLine");
        }

        report.Lines.Add(new ShiftLine { ProductionLineId = request.ProductionLineId });
        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<ShiftReportDto>> SetLineDoneAsync(
        int id,
        int lineId,
        bool done,
        ShiftActor actor,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        // A closed shift is finished with: there is nothing left to mark, or to take back.
        if (report.Status == ShiftReportStatus.Closed)
        {
            return ClosedShift();
        }

        var line = report.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null)
        {
            return Result<ShiftReportDto>.Failure(
                ErrorCode.NotFound,
                "That line is not part of this shift.", "shift.lineNotOnShift");
        }

        // The same people who enter the line's figures say when they are all in: its
        // operator, or the supervisor for an operator who went home without saying so.
        if (!actor.IsManager && line.OperatorUserId != actor.UserId)
        {
            return Invalid(
                $"Only the operator set on {line.ProductionLine.Name} for this shift, the supervisor "
                + "or an administrator can mark it done.",
                "shift.notLineOperatorDone",
                line.ProductionLine.Name);
        }

        // The extruder operator is not finished while a roll he made this shift still waits
        // for its test or its weight: once he has gone home nobody knows the roll, and once
        // it is formed there is nothing left to measure (section 19.57). The supervisor may
        // still mark the line done for him — a roll that cannot be tested, say.
        if (done && line.DoneAt is null && !actor.IsManager && line.ProductionLine.MakesRolls)
        {
            var waiting = await db.Rolls
                .Where(r => r.Batch.ShiftLineId == line.Id && r.Status == RollStatus.NeedsTest)
                .OrderBy(r => r.Id)
                .Select(r => r.RollCode)
                .ToListAsync(cancellationToken);
            if (waiting.Count > 0)
            {
                var named = string.Join(", ", waiting.Take(5)) + (waiting.Count > 5 ? ", …" : string.Empty);
                return Invalid(
                    $"{waiting.Count} roll(s) made this shift still need their test or weight: {named}. "
                    + "Finish them on the Roll Tests tab before marking the extruder done.",
                    "shift.rollsNeedTest",
                    waiting.Count.ToString(CultureInfo.InvariantCulture),
                    named);
            }
        }

        if (done && line.DoneAt is null)
        {
            line.DoneAt = timeProvider.GetUtcNow();
            line.DoneByUserId = actor.UserId;
        }
        else if (!done)
        {
            line.DoneAt = null;
            line.DoneByUserId = null;
        }

        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "{Line} on shift {ShiftId} marked {State} by user {UserId}.",
            line.ProductionLine.Name,
            report.Id,
            done ? "done" : "not done",
            actor.UserId);

        return await LoadAsync(report.Id, cancellationToken);
    }

    public async Task<Result<ShiftReportDto>> UpdateLineAsync(
        int id,
        int lineId,
        UpdateShiftLineRequest request,
        ShiftActor actor,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (report.Status == ShiftReportStatus.Closed)
        {
            return ClosedShift();
        }

        var line = report.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null)
        {
            return Result<ShiftReportDto>.Failure(
                ErrorCode.NotFound,
                "That line is not part of this shift.", "shift.lineNotOnShift");
        }

        // One author per line. Another operator holding the same job may read it, but
        // the figures are the assigned operator's to give (specification section 2).
        if (!actor.IsManager && line.OperatorUserId != actor.UserId)
        {
            return Invalid(
                $"Only the operator set on {line.ProductionLine.Name} for this shift, the supervisor "
                + "or an administrator can change it.",
                "shift.notLineOperator",
                line.ProductionLine.Name);
        }

        var start = ParseTime(request.ProductionStartTime);
        var end = ParseTime(request.ProductionEndTime);

        if (request.ProductionStartTime is not null && start is null)
        {
            return Invalid("The start time must be written as HH:mm, for example 08:00.", "shift.badStartTime");
        }

        if (request.ProductionEndTime is not null && end is null)
        {
            return Invalid("The end time must be written as HH:mm, for example 16:00.", "shift.badEndTime");
        }

        if (request.DowntimeHours is < 0)
        {
            return Invalid("Downtime cannot be negative.", "shift.downtimeNegative");
        }

        // The screen hides these boxes on a line that has no such settings; the server
        // refuses them too, so nothing can arrive by another route and sit in a column
        // that means nothing for that line.
        if (!line.ProductionLine.RecordsMachineSettings
            && (request.MachineSpeed is not null
                || request.FeedDistanceMm is not null
                || request.CycleTimeSeconds is not null))
        {
            return Invalid(
                $"{line.ProductionLine.Name} does not record machine settings. "
                + "Speed, feed distance and cycle time belong to the thermo line.", "shift.lineHasNoSettings", line.ProductionLine.Name);
        }

        // The extruder's settings the same way, on the line that makes the rolls.
        var settings = request.ExtruderSettings;
        decimal?[] given = settings is null
            ? []
            : [settings.Pressure, settings.AverageHeat, settings.Speed, settings.TensionSpeed];
        if (!line.ProductionLine.MakesRolls && given.Any(value => value is not null))
        {
            return Invalid(
                $"{line.ProductionLine.Name} does not record pressure, heat, speed and tension speed. "
                + "They belong to the line that makes the rolls.",
                "shift.lineHasNoExtruderSettings",
                line.ProductionLine.Name);
        }

        // A zero typed to get past the check would be worse than a gap: it reads as a
        // reading. Two decimals are kept, so anything smaller would be stored as zero.
        if (given.Any(value => value is < 0.01m or > 999_999m))
        {
            return Invalid(
                "Pressure, average heat, speed and tension speed must each be above zero. Check the figures.",
                "shift.badExtruderSetting");
        }

        // Downtime longer than the shift itself is a typo worth catching before it
        // reaches a report. Checked on a throwaway instance so nothing is mutated
        // until every rule has passed.
        var candidate = new ShiftLine
        {
            ProductionStartTime = start,
            ProductionEndTime = end,
            DowntimeHours = request.DowntimeHours,
        };

        if (candidate.ActualProductionHours is < 0)
        {
            return Invalid("Downtime is longer than the shift itself. Check the hours.", "shift.downtimeTooLong");
        }

        var workerError = await ValidateWorkersAsync(request.Workers, cancellationToken);
        if (workerError is not null)
        {
            return Invalid(workerError);
        }

        line.ProductionStartTime = start;
        line.ProductionEndTime = end;
        line.DowntimeHours = request.DowntimeHours;
        line.MachineSpeed = request.MachineSpeed;
        line.FeedDistanceMm = request.FeedDistanceMm;
        line.CycleTimeSeconds = request.CycleTimeSeconds;

        // One left out keeps what it was: rolls were already made on the strength of it.
        line.ExtruderPressure = settings?.Pressure ?? line.ExtruderPressure;
        line.ExtruderAverageHeat = settings?.AverageHeat ?? line.ExtruderAverageHeat;
        line.ExtruderSpeed = settings?.Speed ?? line.ExtruderSpeed;
        line.ExtruderTensionSpeed = settings?.TensionSpeed ?? line.ExtruderTensionSpeed;
        line.Notes = Trimmed(request.Notes);

        // The request carries the whole crew, so the list is replaced rather than
        // reconciled — nothing else points at these rows.
        db.Set<ShiftWorker>().RemoveRange(line.Workers);
        line.Workers = request.Workers
            .Select(w => new ShiftWorker
            {
                UserId = w.UserId,
                StaffMemberId = w.StaffMemberId,
                IsTrainee = w.IsTrainee,
                Roles = w.RoleInShiftIds
                    .Distinct()
                    .Select(roleId => new ShiftWorkerRole { RoleId = roleId })
                    .ToList(),
            })
            .ToList();

        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<ShiftReportDto>> SetLineOperatorAsync(
        int id,
        int lineId,
        SetLineOperatorRequest request,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (report.Status == ShiftReportStatus.Closed)
        {
            return ClosedShift();
        }

        var line = report.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null)
        {
            return Result<ShiftReportDto>.Failure(
                ErrorCode.NotFound,
                "That line is not part of this shift.", "shift.lineNotOnShift");
        }

        if (request.OperatorUserId is not null)
        {
            var person = await db.Set<ApplicationUser>()
                .Where(u => u.Id == request.OperatorUserId && u.IsActive)
                .Select(u => new { u.Id, u.FullName })
                .FirstOrDefaultAsync(cancellationToken);

            if (person is null)
            {
                return Invalid("Choose an active person as the operator.", "shift.chooseActiveOperator");
            }

            // The extruder's operator must be an extruder operator, and so on. Read off
            // the line's flags, never its name, so a renamed line keeps the rule.
            var role = OperatorRoleFor(line.ProductionLine);
            if (role is not null)
            {
                var holdsIt = await db.UserRoles
                    .Join(db.Set<ApplicationRole>(), ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
                    .AnyAsync(x => x.UserId == person.Id && x.Name == role, cancellationToken);

                if (!holdsIt)
                {
                    return Invalid(
                        $"{person.FullName} does not hold the job that runs {line.ProductionLine.Name}. "
                        + "Give it to them in Users first.",
                        "shift.operatorLacksRole",
                        person.FullName,
                        line.ProductionLine.Name);
                }
            }
        }

        line.OperatorUserId = request.OperatorUserId;
        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<ShiftReportDto>> RecordElectricityAsync(
        int id,
        RecordElectricityRequest request,
        ShiftActor actor,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (report.Status == ShiftReportStatus.Closed)
        {
            return ClosedShift();
        }

        // The meter is the whole factory's, so any of tonight's operators may read it —
        // but only someone who is on this shift.
        if (!actor.IsManager && !report.Lines.Any(l => l.OperatorUserId == actor.UserId))
        {
            return Invalid(
                "Only an operator on this shift, the supervisor or an administrator can enter "
                + "the electricity.",
                "shift.notShiftOperator");
        }

        if (request.ElectricityStartMeter is not null
            && request.ElectricityEndMeter is not null
            && request.ElectricityEndMeter < request.ElectricityStartMeter)
        {
            return Invalid(
                "The end meter is below the start meter. Check the readings — if the meter "
                + "rolled over or was replaced, record it in the shift's notes.", "shift.meterWentBackwards");
        }

        RecordMeters(report, request.ElectricityStartMeter, request.ElectricityEndMeter, actor.UserId);
        await db.SaveChangesAsync(cancellationToken);

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<ShiftReportDto>> RemoveLineAsync(
        int id,
        int lineId,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (report.Status == ShiftReportStatus.Closed)
        {
            return ClosedShift();
        }

        var line = report.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null)
        {
            return Result<ShiftReportDto>.Failure(
                ErrorCode.NotFound,
                "That line is not part of this shift.", "shift.lineNotOnShift");
        }

        if (report.Lines.Count == 1)
        {
            return Invalid(
                "A shift must have at least one line. Discard the whole shift instead.", "shift.needsALine");
        }

        // Only a line nothing has been recorded against can go — one ticked by
        // mistake. Production records arrive in later phases and will be checked here
        // too; the database's restrict keys are the backstop until then.
        if (line.Workers.Count > 0)
        {
            return Invalid(
                $"{line.ProductionLine.Name} already has workers recorded on it. "
                + "Remove them first if the line did not run.", "shift.lineHasWorkers", line.ProductionLine.Name);
        }

        db.Set<ShiftLine>().Remove(line);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return Invalid(
                "Work has been recorded against this line, so it cannot be removed from the shift.", "shift.lineHasWork");
        }

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<ShiftReportDto>> CloseAsync(
        int id,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (report.Status == ShiftReportStatus.Closed)
        {
            return Invalid("This shift is already closed.", "shift.alreadyClosed");
        }

        // The factory's own rule (specification sections 2 and 7): a shift cannot
        // close while material it took out is unaccounted for. Closing first would
        // leave the leftover with no ticket to come back to, and the shift's waste
        // figure would be wrong for ever.
        var lineIds = report.Lines.Select(l => l.Id).ToList();

        var openTickets = await db.MaterialIssueTickets
            .Where(t => lineIds.Contains(t.ShiftLineId) && t.Status == IssueTicketStatus.Open)
            .Select(t => t.TicketNumber)
            .OrderBy(number => number)
            .ToListAsync(cancellationToken);

        if (openTickets.Count > 0)
        {
            return Invalid(
                $"Ticket{(openTickets.Count == 1 ? "" : "s")} "
                + $"{string.Join(", ", openTickets)} {(openTickets.Count == 1 ? "is" : "are")} "
                + "still open. Weigh the leftover back in and close "
                + $"{(openTickets.Count == 1 ? "it" : "them")} first.");
        }

        // A roll physically in the machine. Its run has no end time and has made no
        // bags, so closing now would leave the shift claiming work it never finished.
        var inThermo = await db.ThermoProductions
            .Where(p => lineIds.Contains(p.ShiftLineId) && p.FinishedAt == null)
            .Select(p => p.Roll.RollCode)
            .OrderBy(code => code)
            .ToListAsync(cancellationToken);

        if (inThermo.Count > 0)
        {
            var one = inThermo.Count == 1;

            return Invalid(
                $"Roll{(one ? "" : "s")} {string.Join(", ", inThermo)} "
                + $"{(one ? "is" : "are")} still in the thermo. Take "
                + $"{(one ? "it" : "them")} out first.");
        }

        var closedAt = timeProvider.GetUtcNow();

        // The mix ends with the shift, because all material goes back to the store at
        // shift end. Nobody opened it and nobody closes it: it is the extruder's part of
        // this shift, and this is that shift ending (specification section 8).
        var running = await db.Batches
            .Where(b => lineIds.Contains(b.ShiftLineId) && b.FinishedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var batch in running)
        {
            batch.FinishedAt = closedAt;
        }

        // A ticket started and never filled took nothing from the store (section 19.53); it
        // does not hold the shift open, and goes with it.
        db.MaterialIssueTickets.RemoveRange(await db.MaterialIssueTickets
            .Where(t => lineIds.Contains(t.ShiftLineId) && t.Status == IssueTicketStatus.Draft)
            .ToListAsync(cancellationToken));

        report.Status = ShiftReportStatus.Closed;
        report.ClosedByUserId = userId;
        report.ClosedAt = closedAt;

        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Shift {Shift} on {Date} ({Lines}) closed by user {UserId}.",
            report.Shift.Name,
            report.ProductionDate,
            string.Join(", ", OrderedLines(report).Select(l => l.ProductionLine.Name)),
            userId);

        return await LoadAsync(id, cancellationToken);
    }

    /// <summary>
    /// The shift that is still running, if there is one. Only ever one, and the database
    /// makes sure of it — but this is what turns the refusal into a sentence naming the
    /// shift to close rather than a constraint violation.
    /// </summary>
    private async Task<ShiftReport?> StillOpenAsync(CancellationToken cancellationToken) =>
        await Query().FirstOrDefaultAsync(r => r.Status == ShiftReportStatus.Open, cancellationToken);

    private static string AlreadyOpenMessage(ShiftReport open) =>
        $"Shift {open.Shift.Name} on {open.ProductionDate:dd/MM/yyyy} is still open. "
        + "The factory works one shift at a time, so close that one first.";

    public async Task<Result<ShiftReportDto>> ReopenAsync(
        int id,
        ReopenShiftReportRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (report.Status != ShiftReportStatus.Closed)
        {
            return Invalid("This shift is already reopened.", "shift.alreadyReopened");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Invalid("Say why the shift is being reopened — it stays on the record.", "shift.sayWhyReopening");
        }

        // Reopening is never blocked. A supervisor who closed A, watched B start, and
        // only then noticed A's meter reading was missing cannot close B — B is really
        // running — so refusing here would mean that reading could never be fixed at all
        // (specification section 2).
        //
        // What it reopens *into* depends on whether anything else is running. Nothing
        // else open means the shift was closed by mistake and work carries on. Something
        // else open means this one is being corrected, not worked: it takes edits to its
        // own record and no production, so nothing can land on the wrong day.
        var running = await StillOpenAsync(cancellationToken);

        report.Status = running is null
            ? ShiftReportStatus.Open
            : ShiftReportStatus.Correcting;
        report.ClosedByUserId = null;
        report.ClosedAt = null;

        var reason = request.Reason.Trim();
        var stamp = timeProvider.GetUtcNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        // Which of the two it reopened into goes on the record as well, so a reader
        // months later can see why this shift took no production while it was open.
        var how = running is null
            ? "Reopened"
            : $"Reopened to correct, while shift {running.Shift.Name} was running";

        report.Notes = string.IsNullOrWhiteSpace(report.Notes)
            ? $"[{how} {stamp}] {reason}"
            : $"{report.Notes}\n[{how} {stamp}] {reason}";

        await db.SaveChangesAsync(cancellationToken);

        // Reopening a closed shift changes figures somebody may already have read,
        // so it is worth finding in the log later.
        logger.LogWarning(
            "Shift {Shift} on {Date} REOPENED by user {UserId}: {Reason}",
            report.Shift.Name,
            report.ProductionDate,
            userId,
            reason);

        return await LoadAsync(id, cancellationToken);
    }

    public async Task<Result<bool>> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return Result<bool>.Failure(ErrorCode.NotFound, "This shift does not exist.", "shift.notFound");
        }

        if (report.Status == ShiftReportStatus.Closed)
        {
            return Result<bool>.Failure(
                ErrorCode.ValidationFailed,
                "A closed shift is part of the record and is kept for ever.", "shift.closedIsKept");
        }

        // Only an empty shift can go — one opened on the wrong day.
        if (report.Lines.Any(l => l.Workers.Count > 0))
        {
            return Result<bool>.Failure(
                ErrorCode.ValidationFailed,
                "This shift already has workers recorded on it. Close it instead.", "shift.hasWorkers");
        }

        // A shift opened from the schedule lets go of its plan, and the plan says why.
        // Left pointing at nothing, the plan would look unopened and the next check of the
        // clock would open the shift again (section 19.30).
        var plans = await db.ScheduledShifts
            .Where(s => s.ShiftReportId == id)
            .ToListAsync(cancellationToken);

        foreach (var plan in plans)
        {
            plan.ShiftReportId = null;
            plan.NotOpenedReason = "It opened, and was then discarded as opened by mistake.";
        }

        db.Set<ShiftReport>().Remove(report);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The database's restrict foreign keys are the backstop for anything
            // recorded against the shift that this check does not know about yet.
            db.ChangeTracker.Clear();
            return Result<bool>.Failure(
                ErrorCode.ValidationFailed,
                "Work has been recorded against this shift, so it cannot be removed. Close it instead.", "shift.hasWork");
        }

        return Result<bool>.Success(true);
    }

    // ---------- helpers ----------

    /// <summary>
    /// Writes the meter readings, and against each one that changed, who wrote it and
    /// when. A reading sent back unchanged keeps its author.
    /// </summary>
    private void RecordMeters(ShiftReport report, decimal? start, decimal? end, int userId)
    {
        var now = timeProvider.GetUtcNow();

        if (start != report.ElectricityStartMeter)
        {
            report.ElectricityStartMeter = start;
            report.ElectricityStartRecordedByUserId = start is null ? null : userId;
            report.ElectricityStartRecordedAt = start is null ? null : now;
        }

        if (end != report.ElectricityEndMeter)
        {
            report.ElectricityEndMeter = end;
            report.ElectricityEndRecordedByUserId = end is null ? null : userId;
            report.ElectricityEndRecordedAt = end is null ? null : now;
        }
    }

    /// <summary>
    /// The job a line's operator must hold, from what the line does: the line that makes
    /// rolls is run by an extruder operator, and so on. Null for a line that does none of
    /// the three, which takes anybody.
    /// </summary>
    // Internal so the shift schedule asks the same question the same way (section 19.30).
    internal static string? OperatorRoleFor(ProductionLine line) =>
        line.MakesRolls ? RoleNames.ExtruderOperator
        : line.FormsBags ? RoleNames.ThermoOperator
        : line.Recycles ? RoleNames.RecyclerOperator
        : null;

    public async Task<Result<ShiftReportDto>> SetStartingShiftAsync(
        int id,
        bool isStartingShift,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var report = await Query().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        // Only the shift being worked. Changing an older one would renumber every roll
        // made since, across shifts whose labels are long stuck on (section 19.56).
        if (report.Status != ShiftReportStatus.Open)
        {
            return Invalid(
                "Only the shift being worked can be made a starting shift or stop being one.",
                "shift.startingShiftOpenOnly");
        }

        var extruder = report.Lines.FirstOrDefault(l => l.ProductionLine.MakesRolls);
        if (extruder is null)
        {
            return Invalid(
                "A starting shift needs the extruder: there would be no roll numbers to start again.",
                "shift.startingShiftNeedsExtruder");
        }

        if (extruder.IsStartingShift == isStartingShift)
        {
            return await LoadAsync(report.Id, cancellationToken);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The counter's row is locked first, so no roll can be logged on a tablet while the
        // shift's rolls are being numbered again — it waits, then takes the next number.
        await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "RollNumberCounters" ("Id", "NextNumber") VALUES (1, 1)
             ON CONFLICT ("Id") DO NOTHING
             """,
            cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "RollNumberCounters" WHERE "Id" = 1 FOR UPDATE""",
            cancellationToken);

        // Every roll of the shift, cancelled and scrapped ones too: each took a number.
        var rolls = await db.Rolls
            .Where(r => r.Batch.ShiftLineId == extruder.Id)
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);
        var rollIds = rolls.Select(r => r.Id).ToList();

        // A roll formed at the thermo has its code printed on bag labels already, and those
        // cannot be called back. The mark stays as it is.
        var formed = await db.ThermoProductions
            .Where(t => rollIds.Contains(t.RollId))
            .Select(t => t.Roll.RollCode)
            .FirstOrDefaultAsync(cancellationToken);
        if (formed is not null)
        {
            return Invalid(
                $"Roll {formed} has gone into the thermo, so its code is on bag labels already. The shift's rolls cannot be numbered again.",
                "shift.startingShiftRollFormed",
                formed);
        }

        // A starting shift counts from 01. Otherwise the shift carries on from the last roll
        // logged before it, as it would have if it had not been ticked.
        var first = 1;
        if (!isStartingShift)
        {
            var before = await db.Rolls
                .Where(r => !rollIds.Contains(r.Id))
                .OrderByDescending(r => r.Id)
                .Select(r => (int?)r.RollNumber)
                .FirstOrDefaultAsync(cancellationToken);
            first = (before ?? 0) + 1;
        }

        var renamed = new List<(Roll Roll, string OldCode, string NewCode)>();
        for (var i = 0; i < rolls.Count; i++)
        {
            var roll = rolls[i];
            var number = first + i;
            var newCode = Renumbered(roll.RollCode, number);
            roll.RollNumber = number;
            if (newCode != roll.RollCode)
            {
                renamed.Add((roll, roll.RollCode, newCode));
            }
        }

        // A new code must name nothing else, now or ever: a code another roll has, or one
        // an old label once carried, would send a scan to the wrong roll. Only possible when
        // two rolls come off in the same minute in the same recipe and colour.
        var newCodes = renamed.Select(r => r.NewCode).ToList();
        var newBarcodes = newCodes.Select(RollCode.AsBarcode).ToList();
        var renamedIds = renamed.Select(r => r.Roll.Id).ToList();
        var clash = await db.Rolls
            .Where(r => !renamedIds.Contains(r.Id) && newCodes.Contains(r.RollCode))
            .Select(r => r.RollCode)
            .FirstOrDefaultAsync(cancellationToken)
            ?? await db.Barcodes
                .Where(b => newBarcodes.Contains(b.Value))
                .Select(b => b.Value)
                .FirstOrDefaultAsync(cancellationToken);
        if (clash is not null)
        {
            return Invalid(
                $"Numbering the rolls again would give a roll the code {clash}, which is already used. Change that roll's out time first.",
                "shift.startingShiftCodeTaken",
                clash);
        }

        var now = timeProvider.GetUtcNow();
        var labels = await db.Barcodes
            .Where(b => b.ObjectType == BarcodeObjectType.Roll && renamedIds.Contains(b.ObjectId) && b.IsActive)
            .ToListAsync(cancellationToken);
        var toPrint = new List<string>();
        foreach (var (roll, oldCode, newCode) in renamed)
        {
            // The printed label stops working: scanned, it says it was replaced. The old
            // row stays so it is still recognised (section 12), and the new label is
            // queued for the label printer.
            var label = labels.FirstOrDefault(b => b.ObjectId == roll.Id);
            if (label is null || label.Value != RollCode.AsBarcode(oldCode))
            {
                // An older roll with a separate R-barcode keeps it; its label goes on working.
                continue;
            }

            label.IsActive = false;
            var replacement = new Barcode
            {
                Value = RollCode.AsBarcode(newCode),
                ObjectType = BarcodeObjectType.Roll,
                ObjectId = roll.Id,
                CreatedAt = now,
                IsActive = true,
            };
            db.Barcodes.Add(replacement);
            toPrint.Add(replacement.Value);
        }

        // Old codes go first, in their own save: a roll may be taking the code another
        // roll of the shift is giving up, and the unique index checks row by row.
        if (renamed.Count > 0)
        {
            foreach (var (roll, _, _) in renamed)
            {
                roll.RollCode = $"~renumbering-{roll.Id.ToString(CultureInfo.InvariantCulture)}";
            }

            await db.SaveChangesAsync(cancellationToken);

            foreach (var (roll, _, newCode) in renamed)
            {
                roll.RollCode = newCode;
            }
        }

        extruder.IsStartingShift = isStartingShift;

        var counter = await db.RollNumberCounters.FirstAsync(c => c.Id == 1, cancellationToken);
        counter.NextNumber = first + rolls.Count;
        if (isStartingShift)
        {
            counter.LastResetAt = now;
            counter.LastResetByUserId = userId;
        }

        if (toPrint.Count > 0)
        {
            db.PrintJobs.Add(new PrintJob
            {
                Barcodes = toPrint,
                Headline = isStartingShift
                    ? $"Rolls numbered again from 01 — starting shift, {report.Shift.Name}"
                    : $"Rolls numbered again — no longer a starting shift, {report.Shift.Name}",
                Source = "Shifts",
                RequestedByUserId = userId,
                RequestedAt = now,
                Status = PrintJobStatus.Pending,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Shift {ShiftReportId} starting shift set to {IsStartingShift} by user {UserId}; {Count} rolls numbered again",
            report.Id, isStartingShift, userId, rolls.Count);

        return await LoadAsync(report.Id, cancellationToken);
    }

    /// <summary>
    /// The roll code with its running number swapped: <c>05N…-White</c> becomes
    /// <c>01N…-White</c>. The rest — recipe, out time, colour — is the roll's and stays,
    /// including a code typed by hand. A code that does not start with its number is left.
    /// </summary>
    private static string Renumbered(string code, int number)
    {
        var digits = 0;
        while (digits < code.Length && char.IsAsciiDigit(code[digits]))
        {
            digits++;
        }

        return digits == 0
            ? code
            : number.ToString("D2", CultureInfo.InvariantCulture) + code[digits..];
    }

    private IQueryable<ShiftReport> Query() =>
        db.Set<ShiftReport>()
            .Include(r => r.Shift)
            .Include(r => r.Lines).ThenInclude(l => l.ProductionLine)
            .Include(r => r.Lines).ThenInclude(l => l.Workers).ThenInclude(w => w.Roles)
            .Include(r => r.Lines).ThenInclude(l => l.Workers).ThenInclude(w => w.StaffMember);

    /// <summary>Lines always read in the same order, so the screen never reshuffles.</summary>
    private static IEnumerable<ShiftLine> OrderedLines(ShiftReport report) =>
        report.Lines.OrderBy(l => l.ProductionLine.Name);

    private async Task<string?> ValidateWorkersAsync(
        IReadOnlyList<SaveShiftWorkerRequest> workers,
        CancellationToken cancellationToken)
    {
        if (workers.Count == 0)
        {
            return null;
        }

        // A system user or a staff member with no account — one, not both (section 19.19).
        if (workers.Any(w => (w.UserId is null) == (w.StaffMemberId is null)))
        {
            return "Each person is either staff with an account or a worker without one, not both.";
        }

        var userIds = workers.Where(w => w.UserId is not null).Select(w => w.UserId!.Value).ToList();
        var staffIds = workers.Where(w => w.StaffMemberId is not null).Select(w => w.StaffMemberId!.Value).ToList();

        if (userIds.Distinct().Count() != userIds.Count || staffIds.Distinct().Count() != staffIds.Count)
        {
            return "Each person may be listed once on a line.";
        }

        var activeUsers = userIds.Count == 0
            ? 0
            : await db.Set<ApplicationUser>()
                .CountAsync(u => userIds.Contains(u.Id) && u.IsActive, cancellationToken);
        var activeStaff = staffIds.Count == 0
            ? 0
            : await db.StaffMembers
                .CountAsync(s => staffIds.Contains(s.Id) && s.IsActive, cancellationToken);

        if (activeUsers != userIds.Count || activeStaff != staffIds.Count)
        {
            return "Everyone listed must still work here.";
        }

        // Listing a job twice for one man says nothing the first entry did not, and it
        // would break the unique index rather than the screen.
        if (workers.Any(w => w.RoleInShiftIds.Distinct().Count() != w.RoleInShiftIds.Count))
        {
            return "A worker's job may be listed once. Tick each job he did, not twice.";
        }

        var roleIds = workers.SelectMany(w => w.RoleInShiftIds).Distinct().ToList();

        if (roleIds.Count == 0)
        {
            return null;
        }

        var knownRoles = await db.Set<ApplicationRole>()
            .CountAsync(r => roleIds.Contains(r.Id), cancellationToken);

        return knownRoles == roleIds.Count ? null : "Choose real jobs for each worker.";
    }

    private static IEnumerable<int> UserIdsOf(ShiftReport report)
    {
        yield return report.OpenedByUserId;

        if (report.SupervisorUserId is not null)
        {
            yield return report.SupervisorUserId.Value;
        }

        if (report.ClosedByUserId is not null)
        {
            yield return report.ClosedByUserId.Value;
        }

        if (report.ElectricityStartRecordedByUserId is not null)
        {
            yield return report.ElectricityStartRecordedByUserId.Value;
        }

        if (report.ElectricityEndRecordedByUserId is not null)
        {
            yield return report.ElectricityEndRecordedByUserId.Value;
        }

        foreach (var line in report.Lines.Where(l => l.OperatorUserId is not null))
        {
            yield return line.OperatorUserId!.Value;
        }

        foreach (var line in report.Lines.Where(l => l.DoneByUserId is not null))
        {
            yield return line.DoneByUserId!.Value;
        }

        foreach (var worker in report.Lines.SelectMany(l => l.Workers).Where(w => w.UserId is not null))
        {
            yield return worker.UserId!.Value;
        }
    }

    /// <summary>
    /// Names for a set of user ids. Users live in Infrastructure and the domain refers
    /// to them by id alone, so names are fetched here rather than joined in the model.
    /// </summary>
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

    private async Task<Result<ShiftReportDto>> LoadAsync(int id, CancellationToken cancellationToken)
    {
        var saved = await Query().FirstAsync(r => r.Id == id, cancellationToken);
        return Result<ShiftReportDto>.Success(await ToDtoAsync(saved, cancellationToken));
    }

    private async Task<ShiftReportDto> ToDtoAsync(ShiftReport report, CancellationToken cancellationToken)
    {
        var names = await UserNamesAsync(UserIdsOf(report), cancellationToken);

        var workers = report.Lines.SelectMany(l => l.Workers).ToList();
        var workerIds = workers.Where(w => w.UserId is not null).Select(w => w.UserId!.Value).Distinct().ToList();

        var employeeNumbers = await db.Set<ApplicationUser>()
            .Where(u => workerIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.EmployeeNumber, cancellationToken);

        var roleIds = workers.SelectMany(w => w.Roles).Select(r => r.RoleId).Distinct().ToList();

        var roleNames = await db.Set<ApplicationRole>()
            .Where(r => roleIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Name ?? string.Empty, cancellationToken);

        return new ShiftReportDto(
            report.Id,
            report.ProductionDate,
            report.ShiftId,
            report.Shift.Name,
            report.Status.ToString(),
            report.Status == ShiftReportStatus.Open,
            report.Status != ShiftReportStatus.Closed,
            report.SupervisorUserId,
            report.SupervisorUserId is null ? null : names.GetValueOrDefault(report.SupervisorUserId.Value),
            report.ElectricityStartMeter,
            report.ElectricityEndMeter,
            report.ElectricityUsed,
            NameOf(names, report.ElectricityStartRecordedByUserId),
            report.ElectricityStartRecordedAt,
            NameOf(names, report.ElectricityEndRecordedByUserId),
            report.ElectricityEndRecordedAt,
            report.Notes,
            names.GetValueOrDefault(report.OpenedByUserId, "—"),
            report.OpenedAt,
            report.ClosedByUserId is null ? null : names.GetValueOrDefault(report.ClosedByUserId.Value),
            report.ClosedAt,
            OrderedLines(report)
                .Select(line => new ShiftLineDto(
                    line.Id,
                    line.ProductionLineId,
                    line.ProductionLine.Name,
                    line.ProductionLine.RecordsMachineSettings,
                    line.ProductionLine.MakesRolls,
                    line.ProductionLine.FormsBags,
                    line.ProductionLine.TakesRawMaterial,
                    line.ProductionLine.Recycles,
                    OperatorRoleFor(line.ProductionLine),
                    line.OperatorUserId,
                    NameOf(names, line.OperatorUserId),
                    Format(line.ProductionStartTime),
                    Format(line.ProductionEndTime),
                    line.DowntimeHours,
                    line.ActualProductionHours,
                    line.MachineSpeed,
                    line.FeedDistanceMm,
                    line.CycleTimeSeconds,
                    line.Notes,
                    line.IsStartingShift,
                    line.Workers
                        .Select(w => new ShiftWorkerDto(
                            w.UserId,
                            w.StaffMemberId,
                            // A staff member brings his own name and number; a user's are
                            // looked up, as Identity is not part of the model.
                            w.StaffMember is { } staff
                                ? staff.EmployeeNumber ?? string.Empty
                                : employeeNumbers.GetValueOrDefault(w.UserId ?? 0, string.Empty),
                            w.StaffMember?.FullName ?? names.GetValueOrDefault(w.UserId ?? 0, "—"),
                            w.Roles.Select(r => r.RoleId).ToList(),
                            w.Roles
                                .Select(r => roleNames.GetValueOrDefault(r.RoleId, string.Empty))
                                .Where(name => name.Length > 0)
                                .Order()
                                .ToList(),
                            w.IsTrainee))
                        .OrderBy(w => w.IsTrainee)
                        .ThenBy(w => w.FullName)
                        .ToList(),
                    line.DoneAt,
                    NameOf(names, line.DoneByUserId),
                    line.ProductionLine.MakesRolls
                        ? new ExtruderSettingsDto(
                            line.ExtruderPressure,
                            line.ExtruderAverageHeat,
                            line.ExtruderSpeed,
                            line.ExtruderTensionSpeed)
                        : null,
                    line.ProductionLine.MakesRolls && !line.HasExtruderSettings))
                .ToList());
    }

    private static string? NameOf(Dictionary<int, string> names, int? userId) =>
        userId is null ? null : names.GetValueOrDefault(userId.Value);

    private static string? Format(TimeOnly? time) =>
        time?.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static TimeOnly? ParseTime(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : TimeOnly.TryParseExact(value.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                ? time
                : null;

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<ShiftReportDto> NotFound() =>
        Result<ShiftReportDto>.Failure(ErrorCode.NotFound, "This shift does not exist.", "shift.notFound");

    private static Result<ShiftReportDto> Invalid(string message) =>
        Result<ShiftReportDto>.Failure(ErrorCode.ValidationFailed, message);

    /// <summary>The same refusal, named so the screens can say it in Arabic.</summary>
    private static Result<ShiftReportDto> Invalid(string message, string code, params string[] args) =>
        Result<ShiftReportDto>.Failure(ErrorCode.ValidationFailed, message, code, args);

    private static Result<ShiftReportDto> ClosedShift() =>
        Invalid("This shift is closed. An administrator must reopen it before anything can change.", "shift.closedReopenFirst");
}
