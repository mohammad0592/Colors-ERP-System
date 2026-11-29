namespace Colors.Domain.Entities.Production;

/// <summary>
/// One handful of bags entered against a run (specification section 19.35).
///
/// The bags come off the machine while the roll is still forming, so they are entered as
/// they are packed — as many times as the men like while the roll runs, and once more
/// after it comes out. Each entry makes that many bags and adds to the run's total on its
/// <see cref="ThermoTestReport"/>. This row remembers who entered how many and when, so
/// the screen can show how the total was reached.
/// </summary>
public class ThermoBagAddition
{
    public int Id { get; set; }

    public int ThermoTestReportId { get; set; }

    public ThermoTestReport ThermoTestReport { get; set; } = null!;

    /// <summary>Bags this entry made. Zero only on the last entry, when nothing more came off.</summary>
    public int BagCount { get; set; }

    public DateTimeOffset AddedAt { get; set; }

    public int AddedByUserId { get; set; }

    /// <summary>
    /// Entered after the roll came out of the machine — the last entry, which closes the
    /// count.
    /// </summary>
    public bool AfterRunEnded { get; set; }
}
