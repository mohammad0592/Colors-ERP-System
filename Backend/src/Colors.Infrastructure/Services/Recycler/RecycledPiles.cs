using Colors.Domain.Entities.MasterData;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Recycler;

/// <summary>
/// Which material a container of recycled material is stocked as (specification section
/// 19.72). Shared by the recycler filling one and a ticket's leftover weighed back in.
/// </summary>
internal static class RecycledPiles
{
    /// <summary>
    /// The material of that colour, or the general one where the colour has none of its own.
    /// Null where the factory has not said what the recycler makes.
    /// </summary>
    public static Task<Material?> ForColourAsync(
        ColorsDbContext db,
        int colourId,
        CancellationToken cancellationToken) =>
        db.Materials
            .Where(m => m.IsRecycledOutput
                        && m.IsActive
                        && (m.RecycledColorId == colourId || m.RecycledColorId == null))
            .OrderBy(m => m.RecycledColorId == null)
            .FirstOrDefaultAsync(cancellationToken);
}
