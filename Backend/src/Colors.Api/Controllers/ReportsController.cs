using System.Security.Claims;
using Colors.Application.Features.Quality;
using Colors.Application.Features.Reports;
using Colors.Domain.Constants;
using Colors.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// Reports (specification section 13).
///
/// Read-only but for the mark that a report has been entered into the accounting system
/// (section 19.73), and for the people who answer for the shift: the administrator, the
/// supervisor, and the inventory manager whose material these figures account for.
/// </summary>
[ApiController]
[Route("api/reports")]
[Authorize(Roles = CanRead)]
public class ReportsController(
    IThermoShiftReportService thermoReports,
    IThermoShiftReportExcel thermoExcel,
    IExtruderShiftReportService extruderReports,
    IExtruderShiftReportExcel extruderExcel,
    IRecycleShiftReportService recycleReports,
    IRecycleShiftReportExcel recycleExcel,
    IMonthlyReportService monthlyReports,
    IMonthlyReportExcel monthlyExcel,
    IStocktakeReportService stocktakeReports,
    IStocktakeReportExcel stocktakeExcel,
    IQualityService quality,
    IQualityShiftReportExcel qualityExcel,
    IDeportedReportService deported) : ApiControllerBase
{
    private const string CanRead =
        $"{RoleNames.Administrator},{RoleNames.Supervisor},"
        + $"{RoleNames.InventoryManagerP},{RoleNames.InventoryManagerR}";

    /// <summary>
    /// The shifts there is a report of — the ones its line worked — and whether each has been
    /// deported to the accounting system (19.73).
    /// </summary>
    [HttpGet("shifts")]
    public async Task<IActionResult> GetShifts(
        [FromQuery] ReportName report,
        CancellationToken cancellationToken)
    {
        return ToResponse(await deported.GetShiftsAsync(report, cancellationToken));
    }

    /// <summary>The months there is a report of, and whether each has been deported.</summary>
    [HttpGet("months")]
    public async Task<IActionResult> GetMonths(CancellationToken cancellationToken)
    {
        return Ok(await deported.GetMonthsAsync(cancellationToken));
    }

    /// <summary>Marks a shift's report as deported, or takes the mark back.</summary>
    [HttpPut("shifts/{shiftReportId:int}/deported")]
    public async Task<IActionResult> SetShiftDeported(
        int shiftReportId,
        [FromQuery] ReportName report,
        SetDeportedRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await deported.SetShiftAsync(
            report, shiftReportId, request.Deported, CurrentUserId(), cancellationToken));
    }

    /// <summary>The same for a month's report. <c>month</c> is "2026-12".</summary>
    [HttpPut("months/{month}/deported")]
    public async Task<IActionResult> SetMonthDeported(
        string month,
        SetDeportedRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await deported.SetMonthAsync(
            month, request.Deported, CurrentUserId(), cancellationToken));
    }

    /// <summary>The applied stocktakes that counted the rolls, and whether each has been deported.</summary>
    [HttpGet("stocktakes")]
    public async Task<IActionResult> GetStocktakes(CancellationToken cancellationToken)
    {
        return Ok(await deported.GetStocktakesAsync(cancellationToken));
    }

    /// <summary>Marks a stocktake's report as deported, or takes the mark back.</summary>
    [HttpPut("stocktakes/{stocktakeId:int}/deported")]
    public async Task<IActionResult> SetStocktakeDeported(
        int stocktakeId,
        SetDeportedRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await deported.SetStocktakeAsync(
            stocktakeId, request.Deported, CurrentUserId(), cancellationToken));
    }

    /// <summary>
    /// The rolls one stocktake took out of the inventory and the rolls that stayed (19.84). The
    /// filters are left off for everything.
    /// </summary>
    [HttpGet("stocktakes/{stocktakeId:int}")]
    public async Task<IActionResult> GetStocktake(
        int stocktakeId,
        CancellationToken cancellationToken,
        [FromQuery] StocktakeReportPart? part = null,
        [FromQuery] int? colorId = null,
        [FromQuery] int? typeId = null)
    {
        return ToResponse(await stocktakeReports.GetAsync(
            stocktakeId, new StocktakeReportFilter(part, colorId, typeId), cancellationToken));
    }

    /// <summary>The same stocktake with the same filters, as an Excel file.</summary>
    [HttpGet("stocktakes/{stocktakeId:int}/excel")]
    public async Task<IActionResult> GetStocktakeExcel(
        int stocktakeId,
        CancellationToken cancellationToken,
        [FromQuery] StocktakeReportPart? part = null,
        [FromQuery] int? colorId = null,
        [FromQuery] int? typeId = null,
        [FromQuery] int utcOffsetMinutes = 0)
    {
        var report = await stocktakeReports.GetAsync(
            stocktakeId, new StocktakeReportFilter(part, colorId, typeId), cancellationToken);
        return report.IsSuccess
            ? Excel(
                stocktakeExcel.Build(report.Value!, Offset(utcOffsetMinutes)),
                $"Stocktake {report.Value!.Number} report.xlsx")
            : ToResponse(report);
    }

    /// <summary>Every Quality Control sample taken on one shift, with the totals (19.67).</summary>
    [HttpGet("quality-shift/{shiftReportId:int}")]
    public async Task<IActionResult> GetQualityShift(
        int shiftReportId,
        CancellationToken cancellationToken)
    {
        return ToResponse(await quality.GetShiftReportAsync(shiftReportId, cancellationToken));
    }

    /// <summary>The same report as an Excel file, its times in the browser's clock.</summary>
    [HttpGet("quality-shift/{shiftReportId:int}/excel")]
    public async Task<IActionResult> GetQualityShiftExcel(
        int shiftReportId,
        CancellationToken cancellationToken,
        [FromQuery] int utcOffsetMinutes = 0)
    {
        var report = await quality.GetShiftReportAsync(shiftReportId, cancellationToken);
        return report.IsSuccess
            ? Excel(
                qualityExcel.Build(report.Value!, Offset(utcOffsetMinutes)),
                $"Quality report {report.Value!.ProductionDate:yyyy-MM-dd} shift {report.Value.ShiftName}.xlsx")
            : ToResponse(report);
    }

    /// <summary>The thermoforming line's report for one shift.</summary>
    [HttpGet("thermo-shift/{shiftReportId:int}")]
    public async Task<IActionResult> GetThermoShift(
        int shiftReportId,
        CancellationToken cancellationToken)
    {
        return ToResponse(await thermoReports.GetAsync(shiftReportId, cancellationToken));
    }

    /// <summary>
    /// The same report as the factory's Excel form, ready to print or send on, with the
    /// screen's details on a second sheet. <c>utcOffsetMinutes</c> is the browser's own, so
    /// the times in it read as the factory's clock.
    /// </summary>
    [HttpGet("thermo-shift/{shiftReportId:int}/excel")]
    public async Task<IActionResult> GetThermoShiftExcel(
        int shiftReportId,
        CancellationToken cancellationToken,
        [FromQuery] int utcOffsetMinutes = 0)
    {
        var report = await thermoReports.GetAsync(shiftReportId, cancellationToken);
        if (!report.IsSuccess)
        {
            return ToResponse(report);
        }

        // No clock on earth is more than fourteen hours from UTC.
        var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes, -14 * 60, 14 * 60));
        var shift = report.Value!;
        var name = $"Thermo report {shift.ProductionDate:yyyy-MM-dd} shift {shift.ShiftName}.xlsx";

        return File(
            thermoExcel.Build(shift, offset),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            name);
    }

    /// <summary>The extruder's report for one shift: every roll made on it.</summary>
    [HttpGet("extruder-shift/{shiftReportId:int}")]
    public async Task<IActionResult> GetExtruderShift(
        int shiftReportId,
        CancellationToken cancellationToken)
    {
        return ToResponse(await extruderReports.GetAsync(shiftReportId, cancellationToken));
    }

    /// <summary>
    /// The same report as an Excel file. <c>utcOffsetMinutes</c> is the browser's own, so
    /// the out times read as the factory's clock: the server knows no time zone.
    /// </summary>
    [HttpGet("extruder-shift/{shiftReportId:int}/excel")]
    public async Task<IActionResult> GetExtruderShiftExcel(
        int shiftReportId,
        CancellationToken cancellationToken,
        [FromQuery] int utcOffsetMinutes = 0)
    {
        var report = await extruderReports.GetAsync(shiftReportId, cancellationToken);
        if (!report.IsSuccess)
        {
            return ToResponse(report);
        }

        // No clock on earth is more than fourteen hours from UTC.
        var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes, -14 * 60, 14 * 60));
        var shift = report.Value!;
        var name = $"Extruder report {shift.ProductionDate:yyyy-MM-dd} shift {shift.ShiftName}.xlsx";

        return File(
            extruderExcel.Build(shift, offset),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            name);
    }

    /// <summary>The recycler's report for one shift: every container it filled (19.68).</summary>
    [HttpGet("recycle-shift/{shiftReportId:int}")]
    public async Task<IActionResult> GetRecycleShift(
        int shiftReportId,
        CancellationToken cancellationToken)
    {
        return ToResponse(await recycleReports.GetAsync(shiftReportId, cancellationToken));
    }

    /// <summary>The same report as an Excel file, its times in the browser's clock.</summary>
    [HttpGet("recycle-shift/{shiftReportId:int}/excel")]
    public async Task<IActionResult> GetRecycleShiftExcel(
        int shiftReportId,
        CancellationToken cancellationToken,
        [FromQuery] int utcOffsetMinutes = 0)
    {
        var report = await recycleReports.GetAsync(shiftReportId, cancellationToken);
        return report.IsSuccess
            ? Excel(
                recycleExcel.Build(report.Value!, Offset(utcOffsetMinutes)),
                $"Recycle report {report.Value!.ProductionDate:yyyy-MM-dd} shift {report.Value.ShiftName}.xlsx")
            : ToResponse(report);
    }

    /// <summary>
    /// What was made in a month, by general code and weight (19.69). <c>month</c> is
    /// "2026-12"; the filters are left off for everything.
    /// </summary>
    [HttpGet("monthly")]
    public async Task<IActionResult> GetMonthly(
        [FromQuery] string month,
        CancellationToken cancellationToken,
        [FromQuery] MonthlyKind? kind = null,
        [FromQuery] int? colorId = null,
        [FromQuery] int? typeId = null)
    {
        return ToResponse(await monthlyReports.GetAsync(
            month, new MonthlyReportFilter(kind, colorId, typeId), cancellationToken));
    }

    /// <summary>The same month with the same filters, as an Excel file.</summary>
    [HttpGet("monthly/excel")]
    public async Task<IActionResult> GetMonthlyExcel(
        [FromQuery] string month,
        CancellationToken cancellationToken,
        [FromQuery] MonthlyKind? kind = null,
        [FromQuery] int? colorId = null,
        [FromQuery] int? typeId = null)
    {
        var report = await monthlyReports.GetAsync(
            month, new MonthlyReportFilter(kind, colorId, typeId), cancellationToken);
        return report.IsSuccess
            ? Excel(monthlyExcel.Build(report.Value!), $"Monthly report {report.Value!.Month:yyyy-MM}.xlsx")
            : ToResponse(report);
    }

    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    private FileContentResult Excel(byte[] file, string name) =>
        File(file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);

    /// <summary>No clock on earth is more than fourteen hours from UTC.</summary>
    private static TimeSpan Offset(int minutes) =>
        TimeSpan.FromMinutes(Math.Clamp(minutes, -14 * 60, 14 * 60));
}
