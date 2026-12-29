using System.Globalization;
using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Domain.Constants;
using Colors.Domain.Entities.Inventory;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Services.ShiftSchedule;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Colors.Infrastructure.Services.Inventory;

/// <summary>
/// The store. Specification section 6.
///
/// One rule holds the whole thing up: <b>stock may never go negative</b>. Every
/// balance change goes through <see cref="MoveAsync"/>, which takes a row lock on the
/// balance, checks it, and writes the movement and the new total in one transaction.
/// A check in code alone would not do — two tablets can pass the same check in the
/// same millisecond.
/// </summary>
public class InventoryService(
    ColorsDbContext db,
    StockLedger ledger,
    FactoryClock clock,
    ILogger<InventoryService> logger) : IInventoryService
{
    public async Task<IReadOnlyList<MaterialStockDto>> GetStockAsync(
        bool belowMinimumOnly = false,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        // A left join, so a material that has never been received still appears — at
        // zero, and below its minimum, which is exactly what the storekeeper needs to
        // see rather than a blank row missing from the list.
        var rows = await db.Materials
            .Where(m => m.IsActive)
            .Where(m => scope == MaterialScope.All
                        || m.Category.IssuedOnTickets == (scope == MaterialScope.RawOnly))
            .Include(m => m.Category)
            .Include(m => m.BaseUnit)
            .Select(m => new
            {
                Material = m,
                Inventory = db.MaterialInventory.FirstOrDefault(i => i.MaterialId == m.Id),
            })
            .ToListAsync(cancellationToken);

        // Recycled material's figure is what its containers hold (sections 19.48 and 19.75).
        // Both are shown, so stock that is in no container is seen rather than looked for.
        var inContainers = await db.RecycledContainers
            .Where(c => c.RemainingWeight > 0 && c.MaterialId != null)
            .GroupBy(c => c.MaterialId!.Value)
            .Select(g => new { MaterialId = g.Key, Weight = g.Sum(c => c.RemainingWeight), Count = g.Count() })
            .ToDictionaryAsync(g => g.MaterialId, cancellationToken);

        return rows
            .Select(r => new MaterialStockDto(
                r.Material.Id,
                r.Material.Code,
                r.Material.Name,
                r.Material.Category.Name,
                r.Material.Category.IssuedOnTickets,
                r.Material.BaseUnit.Name,
                r.Material.BaseUnit.Symbol,
                r.Inventory?.CurrentQuantity ?? 0m,
                r.Material.MinQuantity,
                (r.Inventory?.CurrentQuantity ?? 0m) < r.Material.MinQuantity,
                r.Inventory?.LastUpdated,
                r.Material.WeighedWhenIssued,
                r.Material.IsRecycledOutput,
                r.Material.IsRecycledOutput ? inContainers.GetValueOrDefault(r.Material.Id)?.Weight ?? 0m : null,
                r.Material.IsRecycledOutput ? inContainers.GetValueOrDefault(r.Material.Id)?.Count ?? 0 : null,
                r.Material.RecycledColorId,
                r.Material.CategoryId))
            .Where(dto => !belowMinimumOnly || dto.IsBelowMinimum)
            .OrderBy(dto => dto.Code)
            .ToList();
    }

    public async Task<Result<IReadOnlyList<ReceivingUnitDto>>> GetReceivingUnitsAsync(
        int materialId,
        CancellationToken cancellationToken = default)
    {
        var material = await db.Materials
            .Include(m => m.BaseUnit)
            .FirstOrDefaultAsync(m => m.Id == materialId, cancellationToken);

        if (material is null)
        {
            return Result<IReadOnlyList<ReceivingUnitDto>>.Failure(
                ErrorCode.NotFound,
                "This material does not exist.");
        }

        var packs = await db.MaterialPackagings
            .Include(p => p.Unit)
            .Where(p => p.MaterialId == materialId)
            .ToListAsync(cancellationToken);

        // The base unit is always offered, even with no pack sizes set up: material
        // does arrive loose, and the storekeeper must never be stuck.
        var units = new List<ReceivingUnitDto>
        {
            new(material.BaseUnitId, material.BaseUnit.Name, material.BaseUnit.Symbol, 1m,
                packs.All(p => !p.IsDefaultReceiving)),
        };

        units.AddRange(packs
            .Where(p => p.UnitId != material.BaseUnitId)
            .Select(p => new ReceivingUnitDto(
                p.UnitId,
                p.Unit.Name,
                p.Unit.Symbol,
                p.QuantityInBaseUnit,
                p.IsDefaultReceiving)));

        return Result<IReadOnlyList<ReceivingUnitDto>>.Success(
            units.OrderByDescending(u => u.QuantityInBaseUnit).ToList());
    }

    /// <summary>The movements of the materials a person deals with (section 19.37).</summary>
    private IQueryable<MaterialInventoryMovement> Movements(MaterialScope scope) =>
        db.MaterialInventoryMovements
            .Where(m => scope == MaterialScope.All
                        || m.Material.Category.IssuedOnTickets == (scope == MaterialScope.RawOnly));

    /// <summary>Those of some days, by the factory's clock. No day at an end is no limit there.</summary>
    private IQueryable<MaterialInventoryMovement> Between(
        IQueryable<MaterialInventoryMovement> movements,
        DateOnly? from,
        DateOnly? to)
    {
        if (from is not null)
        {
            var start = clock.StartOf(from.Value);
            movements = movements.Where(m => m.MovementDate >= start);
        }

        // Up to the start of the day after, so the last day is in, to its last second.
        if (to is not null && to < DateOnly.MaxValue)
        {
            var end = clock.StartOf(to.Value.AddDays(1));
            movements = movements.Where(m => m.MovementDate < end);
        }

        return movements;
    }

    public async Task<Page<InventoryMovementDto>> GetMovementsAsync(
        MovementFilter filter,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();

        var matching = Between(Movements(filter.Scope), filter.From, filter.To)
            .Include(m => m.Material).ThenInclude(m => m.BaseUnit)
            .Include(m => m.MovementType)
            .Where(m => filter.MaterialId == null || m.MaterialId == filter.MaterialId)
            .Where(m => filter.CategoryId == null || m.Material.CategoryId == filter.CategoryId)
            .Where(m => filter.MovementTypeId == null || m.MovementTypeId == filter.MovementTypeId)
            .Where(m => filter.UserId == null || m.UserId == filter.UserId);

        var pattern = SearchPattern.Contains(filter.Search);
        if (pattern is not null)
        {
            matching = matching.Where(m => EF.Functions.ILike(m.Material.Name, pattern)
                                           || EF.Functions.ILike(m.Material.Code, pattern));
        }

        var total = await matching.CountAsync(cancellationToken);

        // Newest first; two movements can share a moment, so the id breaks the tie and is
        // part of the cursor.
        var after = Cursor.Decode(page.After, 2);
        var afterAt = after is null ? (DateTimeOffset?)null : Cursor.Moment(after[0]);
        var afterId = after is null ? 0 : (int)after[1];

        var (movements, next) = await PageReader.ReadAsync(
            matching
                .Where(m => afterAt == null
                            || m.MovementDate < afterAt
                            || (m.MovementDate == afterAt && m.Id < afterId))
                .OrderByDescending(m => m.MovementDate)
                .ThenByDescending(m => m.Id),
            page,
            m => Cursor.Encode(Cursor.Of(m.MovementDate), m.Id),
            cancellationToken);

        // Which of these deliveries have been taken back out.
        var shownIds = movements.Select(m => m.Id).ToList();
        var reversed = (await db.MaterialInventoryMovements
                .Where(m => m.ReversesMovementId != null && shownIds.Contains(m.ReversesMovementId.Value))
                .Select(m => m.ReversesMovementId!.Value)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var userIds = movements.Select(m => m.UserId).Distinct().ToList();
        var names = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        var items = movements
            .Select(m => new InventoryMovementDto(
                m.Id,
                m.MaterialId,
                m.Material.Code,
                m.Material.Name,
                m.MovementType.Name,
                m.MovementType.Direction,
                m.Quantity,
                m.Material.BaseUnit.Symbol,
                names.GetValueOrDefault(m.UserId, "—"),
                m.MovementDate,
                m.Notes,
                reversed.Contains(m.Id),
                m.ReversesMovementId))
            .ToList();

        return new Page<InventoryMovementDto>(items, next, total);
    }

    public async Task<MovementChoicesDto> GetMovementChoicesAsync(
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        var movements = Movements(scope);

        var types = await db.MovementTypes
            .Where(t => movements.Any(m => m.MovementTypeId == t.Id))
            .OrderBy(t => t.Id)
            .Select(t => new FilterChoiceDto(t.Id, t.Name))
            .ToListAsync(cancellationToken);
        var users = await db.Set<ApplicationUser>()
            .Where(u => movements.Any(m => m.UserId == u.Id))
            .OrderBy(u => u.FullName)
            .Select(u => new FilterChoiceDto(u.Id, u.FullName))
            .ToListAsync(cancellationToken);
        var first = await movements.MinAsync(m => (DateTimeOffset?)m.MovementDate, cancellationToken);

        return new MovementChoicesDto(types, users, first is null ? null : clock.DayOf(first.Value).Year);
    }

    public async Task<IReadOnlyList<MaterialPeriodDto>> GetPeriodAsync(
        DateOnly? from,
        DateOnly? to,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        // Worked back from what the store holds now rather than added up from the first
        // movement: the figure on the shelf is the one people check, so the days before it
        // are made to lead to it.
        var materials = await db.Materials
            .Where(m => m.IsActive)
            .Where(m => scope == MaterialScope.All
                        || m.Category.IssuedOnTickets == (scope == MaterialScope.RawOnly))
            .Select(m => new
            {
                m.Id,
                Now = db.MaterialInventory
                    .Where(i => i.MaterialId == m.Id)
                    .Select(i => (decimal?)i.CurrentQuantity)
                    .FirstOrDefault() ?? 0m,
            })
            .ToListAsync(cancellationToken);

        var during = await SumsAsync(Between(Movements(scope), from, to), cancellationToken);
        // What has moved since, taken off to get back to the last day asked for.
        var since = to is null || to == DateOnly.MaxValue
            ? []
            : await SumsAsync(Between(Movements(scope), to.Value.AddDays(1), null), cancellationToken);

        return materials
            .Select(m =>
            {
                var after = since.GetValueOrDefault(m.Id) ?? new Sums(0m, 0m, 0);
                var inside = during.GetValueOrDefault(m.Id) ?? new Sums(0m, 0m, 0);
                return new MaterialPeriodDto(m.Id, inside.EndingAt(m.Now - after.In + after.Out));
            })
            .ToList();
    }

    public async Task<Result<IReadOnlyList<MaterialHistoryRowDto>>> GetHistoryAsync(
        int materialId,
        bool byYear = false,
        DateOnly? from = null,
        DateOnly? to = null,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        var known = await db.Materials.AnyAsync(
            m => m.Id == materialId
                 && (scope == MaterialScope.All
                     || m.Category.IssuedOnTickets == (scope == MaterialScope.RawOnly)),
            cancellationToken);
        if (!known)
        {
            return Result<IReadOnlyList<MaterialHistoryRowDto>>.Failure(
                ErrorCode.NotFound, "This material does not exist.");
        }

        var now = await db.MaterialInventory
            .Where(i => i.MaterialId == materialId)
            .Select(i => (decimal?)i.CurrentQuantity)
            .FirstOrDefaultAsync(cancellationToken) ?? 0m;

        // Three figures of each movement, not the movement: which month one falls in is asked
        // of the factory's clock, which the database does not know.
        var moved = await Between(db.MaterialInventoryMovements.Where(m => m.MaterialId == materialId), from, null)
            .Select(m => new { m.MovementDate, m.MovementType.Direction, m.Quantity })
            .ToListAsync(cancellationToken);

        var days = moved.Select(m => (Day: clock.DayOf(m.MovementDate), m.Direction, m.Quantity)).ToList();

        // Back from today: each row ends where the one after it began.
        var closing = now - days
            .Where(d => to is not null && d.Day > to)
            .Sum(d => d.Quantity * d.Direction);
        var rows = new List<MaterialHistoryRowDto>();
        foreach (var period in days
                     .Where(d => to is null || d.Day <= to)
                     .GroupBy(d => d.Day.ToString(byYear ? "yyyy" : "yyyy-MM", CultureInfo.InvariantCulture))
                     .OrderByDescending(g => g.Key, StringComparer.Ordinal))
        {
            var balance = new Sums(
                    period.Where(d => d.Direction > 0).Sum(d => d.Quantity),
                    period.Where(d => d.Direction < 0).Sum(d => d.Quantity),
                    period.Count())
                .EndingAt(closing);
            rows.Add(new MaterialHistoryRowDto(period.Key, balance));
            closing = balance.Opening;
        }

        return Result<IReadOnlyList<MaterialHistoryRowDto>>.Success(rows);
    }

    /// <summary>What came in and went out of one material, neither with a sign.</summary>
    private sealed record Sums(decimal In, decimal Out, int Count)
    {
        public StockBalanceDto EndingAt(decimal closing) => new(closing - In + Out, In, Out, closing, Count);
    }

    private static async Task<Dictionary<int, Sums>> SumsAsync(
        IQueryable<MaterialInventoryMovement> movements,
        CancellationToken cancellationToken)
    {
        var sums = await movements
            .GroupBy(m => new { m.MaterialId, m.MovementType.Direction })
            .Select(g => new { g.Key.MaterialId, g.Key.Direction, Quantity = g.Sum(m => m.Quantity), Count = g.Count() })
            .ToListAsync(cancellationToken);

        return sums
            .GroupBy(s => s.MaterialId)
            .ToDictionary(g => g.Key, g => new Sums(
                g.Where(s => s.Direction > 0).Sum(s => s.Quantity),
                g.Where(s => s.Direction < 0).Sum(s => s.Quantity),
                g.Sum(s => s.Count)));
    }

    public async Task<Result<bool>> ReverseDeliveryAsync(
        int movementId,
        ReverseDeliveryRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var delivery = await db.MaterialInventoryMovements
            .Include(m => m.MovementType)
            .Include(m => m.Material)
            .FirstOrDefaultAsync(m => m.Id == movementId, cancellationToken);
        if (delivery is null)
        {
            return Result<bool>.Failure(ErrorCode.NotFound, "This movement does not exist.", "stock.movementNotFound");
        }

        // Deliveries only. Everything else that moves stock has its own way back — a
        // ticket is returned to or cancelled, a count is adjusted.
        if (delivery.MovementType.Name != MovementTypeNames.Receive)
        {
            return Result<bool>.Failure(
                ErrorCode.ValidationFailed, "Only a delivery can be reversed here.", "stock.onlyDeliveries");
        }

        if (await db.MaterialInventoryMovements.AnyAsync(m => m.ReversesMovementId == movementId, cancellationToken))
        {
            return Result<bool>.Failure(
                ErrorCode.ValidationFailed, "This delivery has already been reversed.", "stock.alreadyReversed");
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null)
        {
            return Result<bool>.Failure(
                ErrorCode.ValidationFailed, "Say why the delivery is being reversed.", "correction.reasonRequired");
        }

        // Out again through the ledger, which refuses to go below nothing: if the material
        // has already been used, the store cannot give back what it does not hold.
        var posted = await ledger.PostAsync(
            delivery.MaterialId,
            MovementTypeNames.AdjustmentOut,
            delivery.Quantity,
            userId,
            $"Reverses the delivery of {delivery.MovementDate:dd/MM/yyyy}: {reason}",
            null,
            null,
            cancellationToken,
            reversesMovementId: delivery.Id);

        return posted.IsSuccess
            ? Result<bool>.Success(true)
            : Result<bool>.Failure(ErrorCode.ValidationFailed, posted.Message ?? "The delivery could not be reversed.");
    }

    public async Task<Result<MaterialStockDto>> ReceiveAsync(
        ReceiveMaterialRequest request,
        int userId,
        MaterialScope scope = MaterialScope.All,
        CancellationToken cancellationToken = default)
    {
        if (request.Quantity <= 0)
        {
            return Invalid("Type how much arrived.", "inventory.typeHowMuch");
        }

        var material = await db.Materials
            .Include(m => m.BaseUnit)
            .Include(m => m.Category)
            .FirstOrDefaultAsync(m => m.Id == request.MaterialId && m.IsActive, cancellationToken);

        if (material is null)
        {
            return Invalid("Choose an active material.", "inventory.chooseActiveMaterial");
        }

        // Recycled material comes into the store only in containers, each with its label
        // (section 19.48). Received here as a loose weight it would be stock no container
        // holds, and nothing could ever be issued from it.
        if (material.IsRecycledOutput)
        {
            return Invalid(
                $"{material.Name} comes from the recycler, in labelled containers. Record it on the Recycler screen.",
                "inventory.recycledFromRecycler",
                material.Name);
        }

        // The raw material and the packing have a storekeeper each (section 19.37). Raw is
        // whatever goes on an issue ticket — read off the category's flag, never its name.
        var isRaw = material.Category.IssuedOnTickets;
        if (scope == MaterialScope.RawOnly && !isRaw)
        {
            return Invalid(
                $"{material.Name} is not raw material. Inventory Manager - P receives it.",
                "inventory.receiveRawOnly",
                material.Name);
        }

        if (scope == MaterialScope.PackingOnly && isRaw)
        {
            return Invalid(
                $"{material.Name} is raw material. Inventory Manager - R receives it.",
                "inventory.receivePackingOnly",
                material.Name);
        }

        // How much of the base unit one delivered unit is worth. Receiving in the base
        // unit needs no pack row; anything else must have one, or the conversion would
        // be a guess.
        decimal perUnit;
        string unitName;

        if (request.UnitId == material.BaseUnitId)
        {
            perUnit = 1m;
            unitName = material.BaseUnit.Name;
        }
        else
        {
            var pack = await db.MaterialPackagings
                .Include(p => p.Unit)
                .FirstOrDefaultAsync(
                    p => p.MaterialId == material.Id && p.UnitId == request.UnitId,
                    cancellationToken);

            if (pack is null)
            {
                return Invalid(
                    $"{material.Name} has no pack size for that unit. "
                    + "Add one in Master Data, or receive it in its base unit.", "inventory.noPackSize", material.Name);
            }

            perUnit = pack.QuantityInBaseUnit;
            unitName = pack.Unit.Name;
        }

        var inBaseUnit = request.Quantity * perUnit;

        var note = string.IsNullOrWhiteSpace(request.Notes)
            ? $"Received {request.Quantity:0.###} {unitName}"
            : $"Received {request.Quantity:0.###} {unitName} — {request.Notes.Trim()}";

        return await MoveAsync(
            material.Id,
            MovementTypeNames.Receive,
            inBaseUnit,
            userId,
            note,
            cancellationToken);
    }

    public async Task<Result<MaterialStockDto>> AdjustAsync(
        AdjustStockRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Invalid("Say why the count differs — it stays on the record.", "inventory.sayWhyCountDiffers");
        }

        if (request.CountedQuantity < 0)
        {
            return Invalid("A stock count cannot be less than nothing.", "inventory.countBelowZero");
        }

        var material = await db.Materials
            .FirstOrDefaultAsync(m => m.Id == request.MaterialId && m.IsActive, cancellationToken);

        if (material is null)
        {
            return Invalid("Choose an active material.", "inventory.chooseActiveMaterial");
        }

        // Recycled material is counted container by container, in a stocktake (section 19.75):
        // a count of the whole pile would change the store without changing any container, and
        // the two would no longer agree.
        if (material.IsRecycledOutput)
        {
            return Invalid(
                $"{material.Name} is counted by its containers, in a stocktake. Scan them on the Stocktaking screen.",
                "inventory.recycledByContainer",
                material.Name);
        }

        var current = await db.MaterialInventory
            .Where(i => i.MaterialId == material.Id)
            .Select(i => (decimal?)i.CurrentQuantity)
            .FirstOrDefaultAsync(cancellationToken) ?? 0m;

        var difference = request.CountedQuantity - current;

        if (difference == 0)
        {
            return Invalid("The count already matches what the system says. Nothing to correct.", "inventory.countAlreadyMatches");
        }

        // Two movement types rather than a signed quantity, because finding less is a
        // different event from finding more and the reports read them differently.
        var typeName = difference > 0 ? MovementTypeNames.AdjustmentIn : MovementTypeNames.AdjustmentOut;

        var note =
            $"Counted {request.CountedQuantity:0.###}, system had {current:0.###} — {request.Reason.Trim()}";

        var result = await MoveAsync(
            material.Id,
            typeName,
            Math.Abs(difference),
            userId,
            note,
            cancellationToken);

        if (result.IsSuccess)
        {
            // An adjustment overrides the ledger, so it is worth finding later.
            logger.LogWarning(
                "Stock of {Material} adjusted from {Before} to {After} by user {UserId}: {Reason}",
                material.Name,
                current,
                request.CountedQuantity,
                userId,
                request.Reason.Trim());
        }

        return result;
    }

    /// <summary>
    /// Posts through the shared ledger, then returns the material's fresh row so the
    /// screen shows the balance the movement produced rather than asking again.
    /// </summary>
    private async Task<Result<MaterialStockDto>> MoveAsync(
        int materialId,
        string movementTypeName,
        decimal quantity,
        int userId,
        string note,
        CancellationToken cancellationToken)
    {
        var posted = await ledger.PostAsync(
            materialId,
            movementTypeName,
            quantity,
            userId,
            note,
            cancellationToken: cancellationToken);

        if (!posted.IsSuccess)
        {
            return Result<MaterialStockDto>.Failure(
                posted.ErrorCode,
                posted.Message ?? "The stock could not be moved.");
        }

        var stock = await GetStockAsync(cancellationToken: cancellationToken);
        return Result<MaterialStockDto>.Success(stock.First(s => s.MaterialId == materialId));
    }

    private static Result<MaterialStockDto> Invalid(string message) =>
        Result<MaterialStockDto>.Failure(ErrorCode.ValidationFailed, message);

    /// <summary>The same refusal, named so the screens can say it in Arabic.</summary>
    private static Result<MaterialStockDto> Invalid(string message, string code, params string[] args) =>
        Result<MaterialStockDto>.Failure(ErrorCode.ValidationFailed, message, code, args);
}
