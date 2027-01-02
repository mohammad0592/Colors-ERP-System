using Colors.Domain.Enums;

namespace Colors.Domain.Entities.System;

/// <summary>
/// Whether one report has been deported — entered into the accounting system (specification
/// section 19.73). "Deported" is the factory's own word, from the Arabic ترحيل.
///
/// The only thing kept about a report. Its figures are still read from the records each
/// time, but whether somebody has typed them into another system is a fact no record here
/// can answer.
///
/// A mark taken back is kept with <see cref="IsDeported"/> off rather than deleted, so the
/// audit log shows who took it back: a report entered twice in the accounts is exactly the
/// question somebody will ask.
/// </summary>
public class DeportedReport
{
    public int Id { get; set; }

    public ReportName Report { get; set; }

    /// <summary>The shift the report is of. Null for the monthly report and a stocktake's.</summary>
    public int? ShiftReportId { get; set; }

    /// <summary>The first day of the month the report is of. The monthly report only.</summary>
    public DateOnly? Month { get; set; }

    /// <summary>The stocktake the report is of (section 19.84). Its report only.</summary>
    public int? StocktakeId { get; set; }

    public bool IsDeported { get; set; }

    /// <summary>Who ticked it, or took the tick away.</summary>
    public int ChangedByUserId { get; set; }

    public DateTimeOffset ChangedAt { get; set; }
}
