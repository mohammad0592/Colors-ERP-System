namespace Colors.Domain.Entities.Production;

/// <summary>
/// The number the next recycled container filled that day gets — the two digits after the
/// C in every container code (specification section 19.48).
///
/// One row per day, as for the bags and the pallets: the count starts again at 1 at
/// midnight, because a new day is a new row.
/// </summary>
public class ContainerNumberCounter
{
    /// <summary>The day, as the factory's clock tells it.</summary>
    public DateOnly Day { get; set; }

    /// <summary>The number the next container that day will be given.</summary>
    public int NextNumber { get; set; } = 1;
}
