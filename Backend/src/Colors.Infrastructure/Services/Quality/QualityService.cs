using Colors.Application.Common.Models;
using Colors.Application.Features.Quality;
using Colors.Domain.Entities.Production;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Quality;

/// <summary>
/// Quality Control (specification section 19.46).
///
/// A roll appears the moment it goes into the thermo. Quality Control takes as many samples
/// of it as it likes while it forms, each judged on one piece's weight, the cut, how solid it
/// is and its colour. Once the roll leaves the machine its samples can still be read, on the
/// shift it ran on, but no more are taken: there is nothing left to sample.
///
/// A failed sample is a warning to the thermo operator, never a stop. The machine keeps
/// running while he fixes it, and the warning stays until a later sample passes.
/// </summary>
public class QualityService(ColorsDbContext db, TimeProvider timeProvider) : IQualityService
{
    public async Task<QualityBoardDto> GetBoardAsync(CancellationToken cancellationToken = default)
    {
        var inMachine = await RunsAsync(Runs().Where(p => p.FinishedAt == null), cancellationToken);

        // Out of the machine, on the shift still open: read, not sampled.
        var finished = await RunsAsync(
            Runs().Where(p => p.FinishedAt != null && p.ShiftLine.ShiftReport.Status == ShiftReportStatus.Open),
            cancellationToken);

        return new QualityBoardDto(inMachine, finished);
    }

    public async Task<Result<QualityRunDto>> TakeSampleAsync(
        int runId,
        TakeSampleRequest request,
        int userId,
        CancellationToken cancellationToken = default)
    {
        var run = await Runs().FirstOrDefaultAsync(p => p.Id == runId, cancellationToken);
        if (run is null)
        {
            return Result<QualityRunDto>.Failure(
                ErrorCode.NotFound, "This roll is not on the thermo.", "quality.runNotFound");
        }

        if (run.FinishedAt is not null)
        {
            return Invalid(
                $"Roll {run.Roll.RollCode} has left the machine. Samples are taken while it forms.",
                "quality.rollOutOfMachine",
                run.Roll.RollCode);
        }

        var product = ProductOf(run);
        if (product is null)
        {
            return Invalid(
                $"Roll {run.Roll.RollCode} names no product, so there is no weight to judge it by.",
                "quality.noProduct",
                run.Roll.RollCode);
        }

        if (product.MinPieceWeight is not { } min || product.MaxPieceWeight is not { } max)
        {
            return Invalid(
                $"{product.Name} has no weight range yet. The administrator sets it in Master Data, "
                + "on the Weight ranges tab.",
                "quality.noRange",
                product.Name);
        }

        if (request.PieceWeight <= 0)
        {
            return Invalid("Weigh one piece and give its weight in grams.", "quality.weightMissing");
        }

        if (!Enum.TryParse<SampleGrade>(request.Cut, ignoreCase: true, out var cut)
            || !Enum.IsDefined(cut)
            || !Enum.TryParse<SampleGrade>(request.Solid, ignoreCase: true, out var solid)
            || !Enum.IsDefined(solid)
            || !Enum.TryParse<SampleColour>(request.Colour, ignoreCase: true, out var colour)
            || !Enum.IsDefined(colour))
        {
            return Invalid("Choose the cut, how solid it is, and its colour.", "quality.chooseGrades");
        }

        var number = await db.QualitySamples
            .Where(s => s.ThermoProductionId == run.Id)
            .Select(s => (int?)s.SampleNumber)
            .MaxAsync(cancellationToken) ?? 0;

        var notes = request.Notes?.Trim();

        db.QualitySamples.Add(new QualitySample
        {
            ThermoProductionId = run.Id,
            SampleNumber = number + 1,
            PieceWeight = request.PieceWeight,
            Cut = cut,
            Solid = solid,
            Colour = colour,
            // The range it was judged by, and the verdict, kept with it.
            MinPieceWeight = min,
            MaxPieceWeight = max,
            Passed = QualitySample.Passes(request.PieceWeight, min, max, cut, solid, colour),
            Notes = string.IsNullOrEmpty(notes) ? null : notes,
            TakenByUserId = userId,
            TakenAt = timeProvider.GetUtcNow(),
        });

        await db.SaveChangesAsync(cancellationToken);

        var saved = await RunsAsync(Runs().Where(p => p.Id == run.Id), cancellationToken);
        return Result<QualityRunDto>.Success(saved[0]);
    }

    public async Task<IReadOnlyList<QualityRangeDto>> GetRangesAsync(CancellationToken cancellationToken = default) =>
        await db.Products
            .AsNoTracking()
            .OrderBy(p => p.Name)
            .Select(p => new QualityRangeDto(p.Id, p.Name, p.ArabicName, p.IsActive, p.MinPieceWeight, p.MaxPieceWeight))
            .ToListAsync(cancellationToken);

    public async Task<Result<QualityRangeDto>> SaveRangeAsync(
        int productId,
        SaveQualityRangeRequest request,
        CancellationToken cancellationToken = default)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == productId, cancellationToken);
        if (product is null)
        {
            return Result<QualityRangeDto>.Failure(
                ErrorCode.NotFound, "This product does not exist.", "quality.productNotFound");
        }

        var cleared = request.MinPieceWeight is null && request.MaxPieceWeight is null;
        if (!cleared && (request.MinPieceWeight is not > 0 || request.MaxPieceWeight is not > 0
                         || request.MaxPieceWeight < request.MinPieceWeight))
        {
            return Result<QualityRangeDto>.Failure(
                ErrorCode.ValidationFailed,
                "Give both ends of the range in grams, the lowest first, each above nothing.",
                "quality.rangeInvalid");
        }

        // Samples already taken keep the range they were judged by; this changes the next.
        product.MinPieceWeight = request.MinPieceWeight;
        product.MaxPieceWeight = request.MaxPieceWeight;
        await db.SaveChangesAsync(cancellationToken);

        return Result<QualityRangeDto>.Success(new QualityRangeDto(
            product.Id, product.Name, product.ArabicName, product.IsActive,
            product.MinPieceWeight, product.MaxPieceWeight));
    }

    // ---------- helpers ----------

    public async Task<Result<QualityShiftReportDto>> GetShiftReportAsync(
        int shiftReportId,
        CancellationToken cancellationToken = default)
    {
        var shift = await db.ShiftReports
            .Include(r => r.Shift)
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == shiftReportId, cancellationToken);
        if (shift is null)
        {
            return Result<QualityShiftReportDto>.Failure(
                ErrorCode.NotFound, "This shift does not exist.", "shift.notFound");
        }

        var lineIds = shift.Lines.Select(l => l.Id).ToList();

        // A run moves to the next shift when it is carried over (section 19.51), so a run
        // may have sampled on this shift though it now sits on another, or the other way
        // round. Every run that touched this shift is read, and each sample is put on the
        // shift its run was on when the sample was taken.
        var carries = await db.ThermoRunCarryOvers
            .Where(c => lineIds.Contains(c.FromShiftLineId) || lineIds.Contains(c.ToShiftLineId))
            .Select(c => c.ThermoProductionId)
            .ToListAsync(cancellationToken);
        var runIds = await db.ThermoProductions
            .Where(p => lineIds.Contains(p.ShiftLineId) || carries.Contains(p.Id))
            .Where(p => p.QualitySamples.Any())
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        var carriedOf = (await db.ThermoRunCarryOvers
                .Where(c => runIds.Contains(c.ThermoProductionId))
                .OrderBy(c => c.CarriedAt)
                .ToListAsync(cancellationToken))
            .GroupBy(c => c.ThermoProductionId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var runs = await RunsAsync(Runs().Where(p => runIds.Contains(p.Id)), cancellationToken);
        var lineOfRun = await db.ThermoProductions
            .Where(p => runIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.ShiftLineId, cancellationToken);

        int LineAt(int runId, DateTimeOffset at)
        {
            if (!carriedOf.TryGetValue(runId, out var moves) || moves.Count == 0)
            {
                return lineOfRun[runId];
            }

            // Before the first carry it was on the shift it was carried from; after each
            // carry, on the shift it was carried into.
            var last = moves.LastOrDefault(m => m.CarriedAt <= at);
            return last?.ToShiftLineId ?? moves[0].FromShiftLineId;
        }

        var rolls = runs
            .Select(run => run with
            {
                Samples = run.Samples.Where(s => lineIds.Contains(LineAt(run.RunId, s.TakenAt))).ToList(),
            })
            .Where(run => run.Samples.Count > 0)
            .OrderBy(run => run.Samples.Min(s => s.TakenAt))
            .ToList();

        var all = rolls.SelectMany(r => r.Samples.Select(s => (r.ProductName, s.Passed))).ToList();
        static QualityTotalsDto Totals(string? product, IReadOnlyCollection<bool> passed) =>
            new(
                product,
                passed.Count,
                passed.Count(p => p),
                passed.Count(p => !p),
                passed.Count == 0 ? null : Math.Round(passed.Count(p => p) * 100m / passed.Count, 1));

        return Result<QualityShiftReportDto>.Success(new QualityShiftReportDto(
            shift.Id,
            shift.ProductionDate,
            shift.Shift.Name,
            shift.Status.ToString(),
            Totals(null, all.Select(a => a.Passed).ToList()),
            all.GroupBy(a => a.ProductName ?? "—")
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => Totals(g.Key, g.Select(a => a.Passed).ToList()))
                .ToList(),
            rolls));
    }

    private IQueryable<ThermoProduction> Runs() =>
        db.ThermoProductions
            .Include(p => p.Roll).ThenInclude(r => r.Color)
            .Include(p => p.Roll).ThenInclude(r => r.Product)
            .Include(p => p.TestReport).ThenInclude(t => t!.Product)
            .Include(p => p.ShiftLine).ThenInclude(l => l.ProductionLine)
            .Include(p => p.ShiftLine).ThenInclude(l => l.ShiftReport).ThenInclude(r => r.Shift)
            .Include(p => p.QualitySamples)
            .AsSplitQuery();

    /// <summary>
    /// What the roll is being made into: what its count says, once there is one, else what
    /// the roll was made for.
    /// </summary>
    private static Domain.Entities.MasterData.Product? ProductOf(ThermoProduction run) =>
        run.TestReport?.Product ?? run.Roll.Product;

    private async Task<List<QualityRunDto>> RunsAsync(
        IQueryable<ThermoProduction> query,
        CancellationToken cancellationToken)
    {
        var runs = await query.OrderByDescending(p => p.StartedAt).ThenByDescending(p => p.Id)
            .ToListAsync(cancellationToken);

        var rollIds = runs.Select(r => r.RollId).Distinct().ToList();
        var barcodes = await db.Barcodes
            .Where(b => b.ObjectType == BarcodeObjectType.Roll && rollIds.Contains(b.ObjectId) && b.IsActive)
            .ToDictionaryAsync(b => b.ObjectId, b => b.Value, cancellationToken);

        var userIds = runs.SelectMany(r => r.QualitySamples).Select(s => s.TakenByUserId).Distinct().ToList();
        var names = await db.Set<ApplicationUser>()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        return runs.Select(run =>
        {
            var product = ProductOf(run);
            var samples = run.QualitySamples
                .OrderBy(s => s.SampleNumber)
                .Select(s => new QualitySampleDto(
                    s.Id,
                    s.SampleNumber,
                    s.PieceWeight,
                    s.MinPieceWeight,
                    s.MaxPieceWeight,
                    s.Cut.ToString(),
                    s.Solid.ToString(),
                    s.Colour.ToString(),
                    s.Passed,
                    QualityWarnings.FailuresOf(s),
                    s.Notes,
                    names.GetValueOrDefault(s.TakenByUserId, "—"),
                    s.TakenAt))
                .ToList();

            return new QualityRunDto(
                run.Id,
                run.Roll.RollCode,
                barcodes.GetValueOrDefault(run.RollId, string.Empty),
                run.Roll.Color.Name,
                product?.Id,
                product?.Name,
                product?.MinPieceWeight,
                product?.MaxPieceWeight,
                run.ShiftLine.ProductionLine.Name,
                run.ShiftLine.ShiftReport.Shift.Name,
                run.ShiftLine.ShiftReport.ProductionDate,
                run.StartedAt,
                run.FinishedAt,
                run.FinishedAt is null,
                samples.Count > 0 && !samples[^1].Passed,
                samples);
        }).ToList();
    }

    private static Result<QualityRunDto> Invalid(string message, string code, params string[] args) =>
        Result<QualityRunDto>.Failure(ErrorCode.ValidationFailed, message, code, args);
}
