using Colors.Domain.Common;
using Colors.Domain.Entities.Barcodes;
using Colors.Domain.Entities.Production;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Recycler;

/// <summary>
/// Gives a recycled container its code (specification section 19.48). Shared by the two
/// places a container is made: the recycler filling one, and a ticket's recycled leftover
/// weighed back in — so a container's code is made one way, wherever it came from.
/// </summary>
internal static class ContainerLabels
{
    /// <summary>The widest time zones there are, UTC-12 to UTC+14.</summary>
    public static bool ValidOffset(int minutes) => minutes is >= -12 * 60 and <= 14 * 60;

    public const string BadOffset =
        "The tablet's time zone is not one that exists. Check its clock settings.";

    /// <summary>
    /// The container's code, from the day's count and the time it was recorded on the
    /// factory's clock, saved as its barcode. The container must already be saved — the
    /// barcode names it by its id. Call inside the caller's transaction: the day's count
    /// stays locked until it ends, so two tablets cannot both be handed 03.
    /// </summary>
    public static async Task<string> GiveCodeAsync(
        ColorsDbContext db,
        RecycledContainer container,
        int utcOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var local = container.RecordedAt.ToOffset(TimeSpan.FromMinutes(utcOffsetMinutes));
        var day = DateOnly.FromDateTime(local.DateTime);

        var taken = await db.Database
            .SqlQuery<int>(
                $"""
                 INSERT INTO "ContainerNumberCounters" ("Day", "NextNumber") VALUES ({day}, 2)
                 ON CONFLICT ("Day") DO UPDATE
                     SET "NextNumber" = "ContainerNumberCounters"."NextNumber" + 1
                 RETURNING "NextNumber" - 1 AS "Value"
                 """)
            .ToListAsync(cancellationToken);

        var code = ContainerCode.For(taken[0], local);

        db.Barcodes.Add(new Barcode
        {
            Value = code,
            ObjectType = BarcodeObjectType.Container,
            ObjectId = container.Id,
            CreatedAt = container.RecordedAt,
            IsActive = true,
        });
        await db.SaveChangesAsync(cancellationToken);

        return code;
    }

    /// <summary>The containers' codes, by container id. Records from before containers have none.</summary>
    public static async Task<Dictionary<int, string>> CodesAsync(
        ColorsDbContext db,
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        return await db.Barcodes
            .Where(b => b.ObjectType == BarcodeObjectType.Container
                        && b.IsActive
                        && wanted.Contains(b.ObjectId))
            .ToDictionaryAsync(b => b.ObjectId, b => b.Value, cancellationToken);
    }
}
