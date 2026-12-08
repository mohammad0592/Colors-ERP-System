namespace Colors.Domain.Entities.Production;

/// <summary>
/// A roll still in the thermo when its shift ended, carried on into the next shift
/// (specification sections 19.30 and 19.51).
///
/// The run moves to the new shift, where it finishes and its roll is weighed. This row is
/// what lets the shift it left still say so: the roll went in on it, some of its bags may
/// have been counted on it, and it was still forming when the shift ended. A roll that
/// forms through more than one shift change has a row for each.
/// </summary>
public class ThermoRunCarryOver
{
    public int Id { get; set; }

    public int ThermoProductionId { get; set; }

    public ThermoProduction ThermoProduction { get; set; } = null!;

    /// <summary>The thermo line of the shift that ended with the roll in the machine.</summary>
    public int FromShiftLineId { get; set; }

    /// <summary>The thermo line of the shift it was carried into.</summary>
    public int ToShiftLineId { get; set; }

    public DateTimeOffset CarriedAt { get; set; }
}
