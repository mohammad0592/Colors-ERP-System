using Colors.Domain.Enums;

namespace Colors.Domain.Entities.Production;

/// <summary>
/// One sample taken from a roll while the thermo forms it, and what Quality Control found
/// (specification section 19.46).
///
/// A roll may be sampled as many times as the man likes, so the samples are numbered 1, 2,
/// 3 within their run. Each is judged on four things — the weight of one piece, the cut,
/// how solid it is, and its colour — and passes only if all four do.
///
/// <b>The range is kept on the sample.</b> The product's weight range lives in Master Data
/// and gets edited. A sample judged against 8.5–9.5 g that passed must still read as having
/// passed next month, whatever the range is then, so the range it was judged by is written
/// down with it, and so is the verdict.
/// </summary>
public class QualitySample
{
    public int Id { get; set; }

    public int ThermoProductionId { get; set; }

    public ThermoProduction ThermoProduction { get; set; } = null!;

    /// <summary>1, 2, 3 … within the run, in the order they were taken.</summary>
    public int SampleNumber { get; set; }

    /// <summary>The weight of one piece, in grams.</summary>
    public decimal PieceWeight { get; set; }

    public SampleGrade Cut { get; set; }

    public SampleGrade Solid { get; set; }

    public SampleColour Colour { get; set; }

    /// <summary>The product's range when the sample was taken, in grams.</summary>
    public decimal MinPieceWeight { get; set; }

    public decimal MaxPieceWeight { get; set; }

    /// <summary>
    /// Passed: the weight in its range, cut and solid Acceptable or Good, the colour pure.
    /// Worked out when it is taken and kept, with the range it was judged by.
    /// </summary>
    public bool Passed { get; set; }

    public string? Notes { get; set; }

    public int TakenByUserId { get; set; }

    public DateTimeOffset TakenAt { get; set; }

    /// <summary>The rule of section 19.46, in one place.</summary>
    public static bool Passes(
        decimal pieceWeight,
        decimal minPieceWeight,
        decimal maxPieceWeight,
        SampleGrade cut,
        SampleGrade solid,
        SampleColour colour) =>
        pieceWeight >= minPieceWeight
        && pieceWeight <= maxPieceWeight
        && cut != SampleGrade.Bad
        && solid != SampleGrade.Bad
        && colour == SampleColour.PureColor;
}
