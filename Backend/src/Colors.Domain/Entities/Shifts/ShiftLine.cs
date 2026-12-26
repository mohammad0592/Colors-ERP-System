using Colors.Domain.Entities.MasterData;

namespace Colors.Domain.Entities.Shifts;

/// <summary>
/// One production line's part of a shift (specification section 2).
///
/// This is what production points at: a single foreign key that answers *which line,
/// which shift, which day* at once. The extruder and the thermo rarely run identical
/// hours, so the times and the downtime live here rather than on the shift.
/// </summary>
public class ShiftLine
{
    public int Id { get; set; }

    public int ShiftReportId { get; set; }

    public ShiftReport ShiftReport { get; set; } = null!;

    public int ProductionLineId { get; set; }

    public ProductionLine ProductionLine { get; set; } = null!;

    // ---- what the paper form records --------------------------------------

    /// <summary>When production actually started, which may differ from the shift's nominal start.</summary>
    public TimeOnly? ProductionStartTime { get; set; }

    public TimeOnly? ProductionEndTime { get; set; }

    /// <summary>Hours this line stood still. Subtracted from its running time.</summary>
    public decimal? DowntimeHours { get; set; }

    /// <summary>
    /// The operator answerable for this line this shift — the Extruder, Thermoforming or
    /// Recycler Operator — chosen by the supervisor when the shift starts.
    ///
    /// Only this person, the supervisor and the administrator may fill in the line's
    /// configuration (specification section 2). Somebody else holding the same job can
    /// read it, but the figures have one author.
    /// </summary>
    public int? OperatorUserId { get; set; }

    /// <summary>The operator's own notes for this line, apart from the other lines'.</summary>
    public string? Notes { get; set; }

    /// <summary>
    /// When the line's operator said he had finished entering the shift's figures for this
    /// line (specification section 19.45). Null while he has not — or has taken it back to
    /// add something he forgot.
    ///
    /// A shift's figures are often not all in by the time on the clock, so a shift does not
    /// close at its end until every line on it is done; the next planned shift waits for it.
    /// Marking a line done does not lock it: until the shift closes the figures can still be
    /// put right.
    /// </summary>
    public DateTimeOffset? DoneAt { get; set; }

    /// <summary>Who marked the line done: its operator, or the supervisor for him.</summary>
    public int? DoneByUserId { get; set; }

    /// <summary>
    /// The extruder only: this shift starts a new run of roll numbers, and opening it put
    /// the count back to 01 (specification section 19.16). Ticked by the supervisor when he
    /// opens the shift, off unless he does — most shifts carry on from the one before.
    ///
    /// Kept on the line, not just acted on, so the record says why the numbers start again
    /// here: a roll 01 in the middle of the week is otherwise a question nobody can answer.
    /// </summary>
    public bool IsStartingShift { get; set; }

    // No electricity here: the factory has one meter for the whole building, so the
    // reading belongs to the shift (specification section 2).

    // ---- machine settings, thermo only ------------------------------------
    // Units from the real form: cycles per hour, millimetres, seconds. Guarded by
    // ProductionLine.RecordsMachineSettings.

    /// <summary>Forming speed, cycles per hour — 580 on the July form.</summary>
    public int? MachineSpeed { get; set; }

    /// <summary>Feed distance in millimetres — 1220 on the July form.</summary>
    public int? FeedDistanceMm { get; set; }

    /// <summary>Seconds per forming cycle — 8 on the July form.</summary>
    public decimal? CycleTimeSeconds { get; set; }

    // ---- machine settings, extruder only ----------------------------------
    // What the extruder was set to while it made the shift's rolls (section 19.74). Columns
    // of their own rather than the thermo's: its speed is cycles an hour, which an extruder
    // does not have. Guarded by ProductionLine.MakesRolls.

    public decimal? ExtruderPressure { get; set; }

    public decimal? ExtruderAverageHeat { get; set; }

    public decimal? ExtruderSpeed { get; set; }

    public decimal? ExtruderTensionSpeed { get; set; }

    /// <summary>
    /// All four are in. No roll is logged before they are: written down afterwards they would
    /// be what somebody remembers, and a bad roll could not be traced to how the machine ran.
    /// </summary>
    public bool HasExtruderSettings =>
        ExtruderPressure is not null
        && ExtruderAverageHeat is not null
        && ExtruderSpeed is not null
        && ExtruderTensionSpeed is not null;

    /// <summary>Who worked this line. A man works the extruder or the thermo, not "the shift".</summary>
    public List<ShiftWorker> Workers { get; set; } = [];

    /// <summary>
    /// Hours actually producing: end minus start, less downtime. Also calculated.
    /// The July form recorded 08:00 to 16:00 with no downtime, and wrote 8.
    /// </summary>
    public decimal? ActualProductionHours
    {
        get
        {
            if (ProductionStartTime is null || ProductionEndTime is null)
            {
                return null;
            }

            var start = ProductionStartTime.Value.ToTimeSpan();
            var end = ProductionEndTime.Value.ToTimeSpan();

            // 00:00 as an end time means midnight at the end of the day, as shift B
            // uses it — otherwise 16:00 to 00:00 would come out as minus sixteen hours.
            if (end <= start)
            {
                end += TimeSpan.FromHours(24);
            }

            return (decimal)(end - start).TotalHours - (DowntimeHours ?? 0);
        }
    }
}
