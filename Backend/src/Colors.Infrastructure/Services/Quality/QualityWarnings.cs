using Colors.Application.Features.Quality;
using Colors.Domain.Entities.Production;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Quality;

/// <summary>
/// The warning a roll in the thermo carries when its latest quality sample failed
/// (specification section 19.46). Read by Quality Control and by the thermo's own screen,
/// so both say the same thing about the same roll.
///
/// The latest sample decides it: a failed sample warns the operator, and the warning
/// stays until a later sample of the same roll passes — the proof that what he changed
/// worked.
/// </summary>
internal static class QualityWarnings
{
    public static async Task<IReadOnlyDictionary<int, QualityWarningDto>> ForRunsAsync(
        ColorsDbContext db,
        IReadOnlyCollection<int> runIds,
        CancellationToken cancellationToken)
    {
        if (runIds.Count == 0)
        {
            return new Dictionary<int, QualityWarningDto>();
        }

        var latest = await db.QualitySamples
            .AsNoTracking()
            .Where(s => runIds.Contains(s.ThermoProductionId))
            .GroupBy(s => s.ThermoProductionId)
            .Select(g => g.OrderByDescending(s => s.SampleNumber).First())
            .ToListAsync(cancellationToken);

        return latest
            .Where(s => !s.Passed)
            .ToDictionary(
                s => s.ThermoProductionId,
                s => new QualityWarningDto(s.SampleNumber, FailuresOf(s), s.TakenAt));
    }

    /// <summary>What failed a sample — weight, cut, solid, colour — in that order.</summary>
    public static IReadOnlyList<string> FailuresOf(QualitySample sample)
    {
        var failures = new List<string>();
        if (sample.PieceWeight < sample.MinPieceWeight || sample.PieceWeight > sample.MaxPieceWeight)
        {
            failures.Add("weight");
        }

        if (sample.Cut == SampleGrade.Bad)
        {
            failures.Add("cut");
        }

        if (sample.Solid == SampleGrade.Bad)
        {
            failures.Add("solid");
        }

        if (sample.Colour != SampleColour.PureColor)
        {
            failures.Add("colour");
        }

        return failures;
    }
}
