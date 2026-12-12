using System.Security.Claims;
using Colors.Application.Common.Models;
using Colors.Application.Features.ShiftReports;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// Shift reports — one date, one shift, for the whole factory, with the lines that
/// ran hanging underneath (specification section 2).
///
/// Any signed-in worker may read them: an operator needs to know which shift is open
/// before recording anything against it. Opening, filling in and closing belong to the
/// Supervisor and the Administrator, which is what section 3 says. Reopening a closed
/// shift is the Administrator's alone — it changes figures somebody may already have
/// acted on.
/// </summary>
[ApiController]
[Route("api/shift-reports")]
[Authorize]
public class ShiftReportsController(IShiftReportService reports) : ApiControllerBase
{
    private const string CanRun = $"{RoleNames.Administrator},{RoleNames.Supervisor}";

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] int? productionLineId = null,
        [FromQuery] bool openOnly = false,
        CancellationToken cancellationToken = default)
    {
        return Ok(await reports.GetAllAsync(productionLineId, openOnly, cancellationToken));
    }

    /// <summary>The Shifts screen's list, a page at a time (section 19.41).</summary>
    [HttpGet("paged")]
    public async Task<IActionResult> GetPage(
        [FromQuery] int? productionLineId = null,
        [FromQuery] bool openOnly = false,
        [FromQuery] string? after = null,
        [FromQuery] int size = PageRequest.DefaultSize,
        CancellationToken cancellationToken = default)
    {
        return Ok(await reports.GetPageAsync(
            productionLineId, openOnly, new PageRequest(after, size), cancellationToken));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken)
    {
        return ToResponse(await reports.GetAsync(id, cancellationToken));
    }

    [HttpPost]
    [Authorize(Roles = CanRun)]
    public async Task<IActionResult> Open(
        [FromBody] OpenShiftReportRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.OpenAsync(request, CurrentUserId(), cancellationToken));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = CanRun)]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] UpdateShiftReportRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.UpdateAsync(id, request, CurrentUserId(), cancellationToken));
    }

    // ---------- the lines that ran ----------

    /// <summary>Adds a line that started after the shift was opened.</summary>
    [HttpPost("{id:int}/lines")]
    [Authorize(Roles = CanRun)]
    public async Task<IActionResult> AddLine(
        int id,
        [FromBody] AddShiftLineRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.AddLineAsync(id, request, cancellationToken));
    }

    /// <summary>
    /// A line's configuration. Open to anyone signed in at the door; the service lets
    /// through only the line's own operator, the supervisor and the administrator.
    /// </summary>
    [HttpPut("{id:int}/lines/{lineId:int}")]
    public async Task<IActionResult> UpdateLine(
        int id,
        int lineId,
        [FromBody] UpdateShiftLineRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.UpdateLineAsync(id, lineId, request, Actor(), cancellationToken));
    }

    /// <summary>
    /// The line's operator marks it done — every figure of the shift is in — or takes it
    /// back (section 19.45). Open at the door like the line's configuration; the service
    /// lets through only the line's own operator, the supervisor and the administrator.
    /// </summary>
    [HttpPut("{id:int}/lines/{lineId:int}/done")]
    public async Task<IActionResult> SetLineDone(
        int id,
        int lineId,
        [FromBody] SetLineDoneRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.SetLineDoneAsync(id, lineId, request.Done, Actor(), cancellationToken));
    }

    /// <summary>The supervisor puts an operator on a line.</summary>
    [HttpPut("{id:int}/lines/{lineId:int}/operator")]
    [Authorize(Roles = CanRun)]
    public async Task<IActionResult> SetLineOperator(
        int id,
        int lineId,
        [FromBody] SetLineOperatorRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.SetLineOperatorAsync(id, lineId, request, cancellationToken));
    }

    /// <summary>The meter, shared by every line. Any of the shift's operators may enter it.</summary>
    [HttpPut("{id:int}/electricity")]
    public async Task<IActionResult> RecordElectricity(
        int id,
        [FromBody] RecordElectricityRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.RecordElectricityAsync(id, request, Actor(), cancellationToken));
    }

    /// <summary>Takes a line off a shift when it turned out not to run.</summary>
    [HttpDelete("{id:int}/lines/{lineId:int}")]
    [Authorize(Roles = CanRun)]
    public async Task<IActionResult> RemoveLine(
        int id,
        int lineId,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.RemoveLineAsync(id, lineId, cancellationToken));
    }

    [HttpPost("{id:int}/close")]
    [Authorize(Roles = CanRun)]
    public async Task<IActionResult> Close(int id, CancellationToken cancellationToken)
    {
        return ToResponse(await reports.CloseAsync(id, CurrentUserId(), cancellationToken));
    }

    /// <summary>
    /// Changes whether the open shift is the extruder's starting shift, and numbers its
    /// rolls again to match (specification section 19.56).
    /// </summary>
    [HttpPut("{id:int}/starting-shift")]
    [Authorize(Roles = CanRun)]
    public async Task<IActionResult> SetStartingShift(
        int id,
        SetStartingShiftRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.SetStartingShiftAsync(
            id, request.IsStartingShift, CurrentUserId(), cancellationToken));
    }

    /// <summary>Reopens a closed shift. Administrator only, and the reason is kept.</summary>
    [HttpPost("{id:int}/reopen")]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Reopen(
        int id,
        [FromBody] ReopenShiftReportRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await reports.ReopenAsync(id, request, CurrentUserId(), cancellationToken));
    }

    /// <summary>Removes an empty shift opened by mistake — never one with work on it.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = CanRun)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await reports.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : ToResponse(result);
    }

    /// <summary>Who is acting and whether they run the shift. From the token, never the body.</summary>
    private ShiftActor Actor() =>
        new(CurrentUserId(), User.IsInRole(RoleNames.Administrator) || User.IsInRole(RoleNames.Supervisor));

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
}
