namespace Colors.Domain.Enums;

/// <summary>
/// The reports on the Reports screen (specification sections 19.68 and 19.73). The first
/// four are of one shift, the monthly one of a month, and the stocktake's of one stocktake
/// (section 19.84).
/// </summary>
public enum ReportName
{
    Extruder = 1,
    Thermo = 2,
    Recycle = 3,
    Quality = 4,
    Monthly = 5,
    Stocktake = 6,
}
