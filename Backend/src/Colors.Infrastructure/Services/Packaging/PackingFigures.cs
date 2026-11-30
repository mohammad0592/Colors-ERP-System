namespace Colors.Infrastructure.Services.Packaging;

/// <summary>
/// Packing's count and weight added up over its ticket lines (specification section 19.39).
///
/// Each line has one figure for certain and may have the other. A total is the sum of
/// the lines that gave it — and no total at all where none did, never a zero that would
/// read as nothing used.
/// </summary>
internal static class PackingFigures
{
    public static decimal? Sum(IEnumerable<decimal?> values)
    {
        var known = values.Where(v => v is not null).ToList();
        return known.Count == 0 ? null : known.Sum();
    }

    /// <summary>Out less back, where what went out is known.</summary>
    public static decimal? Used(decimal? issued, decimal? returned) =>
        issued is null ? null : issued - (returned ?? 0m);
}
