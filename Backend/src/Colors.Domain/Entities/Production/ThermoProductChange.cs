using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Shifts;

namespace Colors.Domain.Entities.Production;

/// <summary>
/// The product the thermo is making on one shift, set at the top of its screen
/// (specification section 19.49).
///
/// The mould on the machine is the product, and it is changed rarely — so it is set once
/// for the shift and every roll put in takes it, instead of being chosen roll by roll.
/// Each setting is a row rather than one column overwritten: a mould change in the middle of
/// a shift then stays on record, who made it and when, and the product now is simply the
/// latest row. A new shift is a new shift line with no rows, so it starts with nothing set.
/// </summary>
public class ThermoProductChange
{
    public int Id { get; set; }

    /// <summary>The thermo line's part of the shift.</summary>
    public int ShiftLineId { get; set; }

    public ShiftLine ShiftLine { get; set; } = null!;

    public int ProductId { get; set; }

    public Product Product { get; set; } = null!;

    public int SetByUserId { get; set; }

    public DateTimeOffset SetAt { get; set; }
}
