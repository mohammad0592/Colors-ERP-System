using System.Security.Claims;
using Colors.Application.Features.Thermo;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// Line 2 — thermoforming (specification section 9).
///
/// The run and the counting both belong to the Thermo Operator: the line has one crew,
/// and the man who ran the roll counts what came out (section 19.31).
///
/// Reading is open to any signed-in worker.
/// </summary>
[ApiController]
[Route("api/thermo")]
[Authorize]
public class ThermoController(IThermoService thermo) : ApiControllerBase
{
    private const string CanForm = $"{RoleNames.Administrator},{RoleNames.ThermoOperator}";
    private const string CanTest = $"{RoleNames.Administrator},{RoleNames.ThermoOperator}";

    // Corrections (section 19.27). A count typed wrong is the thermo operator's own fresh
    // mistake, so he puts it right himself as well as the supervisor (section 19.43); the
    // correction still never takes away a bag already on a pallet, and keeps who made it
    // and why. Taking back a wrong start is his too; and a defective bag is found by
    // whoever packs it.
    private const string CanCorrect =
        $"{RoleNames.Administrator},{RoleNames.Supervisor},{RoleNames.ThermoOperator}";
    private const string CanUndoStart =
        $"{RoleNames.Administrator},{RoleNames.Supervisor},{RoleNames.ThermoOperator}";
    private const string CanMarkDefective =
        $"{RoleNames.Administrator},{RoleNames.Supervisor},{RoleNames.ThermoOperator}";

    // ---------- runs ----------

    /// <summary>
    /// Runs. <c>currentShiftOnly</c> is the line screen's view (specification section 19.6).
    /// </summary>
    [HttpGet("runs")]
    public async Task<IActionResult> GetRuns(
        [FromQuery] int? shiftLineId = null,
        [FromQuery] bool openOnly = false,
        [FromQuery] bool currentShiftOnly = false,
        CancellationToken cancellationToken = default)
    {
        return Ok(await thermo.GetRunsAsync(
            shiftLineId, openOnly, currentShiftOnly, cancellationToken));
    }

    [HttpGet("runs/{id:int}")]
    public async Task<IActionResult> GetRun(int id, CancellationToken cancellationToken)
    {
        return ToResponse(await thermo.GetRunAsync(id, cancellationToken));
    }

    /// <summary>Rolls that have been measured and not yet formed.</summary>
    [HttpGet("available-rolls")]
    public async Task<IActionResult> GetAvailableRolls(CancellationToken cancellationToken)
    {
        return Ok(await thermo.GetAvailableRollsAsync(cancellationToken));
    }

    /// <summary>Scan a roll to start forming. Everything else is inherited from it.</summary>
    [HttpPost("runs")]
    [Authorize(Roles = CanForm)]
    public async Task<IActionResult> StartRun(
        [FromBody] StartThermoRunRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await thermo.StartRunAsync(request, CurrentUserId(), cancellationToken));
    }

    /// <summary>The product the thermo is making on this line of the shift, and its history.</summary>
    [HttpGet("lines/{shiftLineId:int}/product")]
    public async Task<IActionResult> GetLineProduct(int shiftLineId, CancellationToken cancellationToken)
    {
        return ToResponse(await thermo.GetLineProductAsync(shiftLineId, cancellationToken));
    }

    /// <summary>
    /// Sets the product the thermo is making on this line of the shift (section 19.49). A
    /// mould change is the operator's own work on the floor, or the supervisor's.
    /// </summary>
    [HttpPut("lines/{shiftLineId:int}/product")]
    [Authorize(Roles = CanCorrect)]
    public async Task<IActionResult> SetLineProduct(
        int shiftLineId,
        [FromBody] SetThermoProductRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(
            await thermo.SetLineProductAsync(shiftLineId, request, CurrentUserId(), cancellationToken));
    }

    [HttpPost("runs/{id:int}/finish")]
    [Authorize(Roles = CanForm)]
    public async Task<IActionResult> FinishRun(
        int id,
        [FromBody] FinishThermoRunRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await thermo.FinishRunAsync(id, request, cancellationToken));
    }

    /// <summary>
    /// Takes the roll out before it is finished, with the reason (section 19.23). It goes
    /// back to stock as Not completed; what it made so far is counted next.
    /// </summary>
    [HttpPost("runs/{id:int}/unfinished")]
    [Authorize(Roles = CanForm)]
    public async Task<IActionResult> LeaveUnfinished(
        int id,
        [FromBody] LeaveRunUnfinishedRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await thermo.LeaveUnfinishedAsync(id, request, cancellationToken));
    }

    /// <summary>
    /// Corrects counts saved wrong (sections 19.27 and 19.43): the thermo operator who typed
    /// them or the supervisor. It adds or cancels bags; a bag already on a pallet is never
    /// taken away by it.
    /// </summary>
    [HttpPost("runs/{id:int}/test/correct")]
    [Authorize(Roles = CanCorrect)]
    public async Task<IActionResult> CorrectTest(
        int id,
        [FromBody] CorrectThermoTestRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(
            await thermo.CorrectTestReportAsync(id, request, CurrentUserId(), cancellationToken));
    }

    /// <summary>
    /// Takes back a run started with the wrong roll, while it is in the machine (section
    /// 19.27). The operator who scanned it may, as may a supervisor.
    /// </summary>
    [HttpPost("runs/{id:int}/undo-start")]
    [Authorize(Roles = CanUndoStart)]
    public async Task<IActionResult> UndoStart(
        int id,
        [FromBody] UndoThermoStartRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(
            await thermo.UndoStartAsync(id, request, CurrentUserId(), cancellationToken),
            "ThermoProduction");
    }

    /// <summary>Marks a bag not on a pallet defective (section 19.27). Floor work.</summary>
    [HttpPost("bags/{id:int}/defective")]
    [Authorize(Roles = CanMarkDefective)]
    public async Task<IActionResult> MarkBagDefective(
        int id,
        [FromBody] MarkBagDefectiveRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(
            await thermo.MarkBagDefectiveAsync(id, request, CurrentUserId(), cancellationToken));
    }

    /// <summary>The counts. Saving them creates the bags and prints their labels.</summary>
    [HttpPost("runs/{id:int}/test")]
    [Authorize(Roles = CanTest)]
    public async Task<IActionResult> SaveTest(
        int id,
        [FromBody] SaveThermoTestRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(
            await thermo.SaveTestReportAsync(id, request, CurrentUserId(), cancellationToken));
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
}
