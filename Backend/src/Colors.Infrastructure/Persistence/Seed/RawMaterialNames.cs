namespace Colors.Infrastructure.Persistence.Seed;

/// <summary>
/// The English names of the raw materials the first recipes are written with (section
/// 19.50). The recipe seeder finds its materials by name, so the two seeders share them
/// here rather than each spelling them out and one day disagreeing.
/// </summary>
internal static class RawMaterialNames
{
    public const string Gpps = "GPPS Granules – Absorbent";
    public const string Talc = "Talc Powder";
    public const string Nucleating = "Nucleating Agent (Normal Foam)";
    public const string Absorbent = "Absorbent Agent";

    public const string RecycledWhiteCode = "RECYCLE W";
    public const string RecycledBlackCode = "RECYCLE";

    /// <summary>The generic colouring the first recipes named, retired for the colours themselves.</summary>
    public const string GenericColouring = "Coloring Agent";
}
