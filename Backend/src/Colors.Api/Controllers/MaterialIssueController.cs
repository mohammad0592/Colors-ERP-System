using System.Security.Claims;
using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Application.Features.MaterialIssue;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Colors.Api.Controllers;

/// <summary>
/// Material issue and return (specification section 7).
///
/// Issuing and taking the leftover back belong to the Inventory Manager — he is the
/// one at the store counter with the scale. Reading is open to any signed-in worker,
/// because the supervisor closing a shift needs to see what is still outstanding.
/// </summary>
[ApiController]
[Route("api/material-issue")]
[Authorize]
public class MaterialIssueController(IMaterialIssueService tickets) : ApiControllerBase
{
    // Raw tickets are the raw storekeeper's, packing tickets the packing storekeeper's
    // (sections 19.37 and 19.38). The line operators issue to their own line too (19.60):
    // the extruder operator raw material and packing, the thermo operator packing. Which
    // kind and which line each may touch is checked on the ticket.
    private const string CanIssue =
        $"{RoleNames.Administrator},{RoleNames.InventoryManagerR},{RoleNames.InventoryManagerP},"
        + $"{RoleNames.ExtruderOperator},{RoleNames.ThermoOperator}";

    // The storekeeper who issued it may cancel his own mistake (19.27). The supervisor once
    // could too; the store is the storekeeper's alone now (19.31).
    private const string CanCancel = CanIssue;

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] int? shiftReportId = null,
        [FromQuery] bool openOnly = false,
        [FromQuery] MaterialScope scope = MaterialScope.All,
        [FromQuery] string? after = null,
        [FromQuery] int size = PageRequest.DefaultSize,
        CancellationToken cancellationToken = default)
    {
        // An operator's list is his own line's tickets, whatever kind is asked for (19.60).
        // The supervisor sees every ticket, even one who also works a line.
        var operatorId = User.IsInRole(RoleNames.Supervisor) ? null : Scope().OperatorUserId;
        return Ok(await tickets.GetAllAsync(
            shiftReportId, openOnly, new IssueScope(scope, operatorId), new PageRequest(after, size), cancellationToken));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.GetAsync(id, cancellationToken));
    }

    /// <summary>Issues the material and takes it out of the store, both or neither.</summary>
    [HttpPost]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> Create(
        [FromBody] CreateIssueTicketRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.CreateAsync(request, CurrentUserId(), Scope(), cancellationToken));
    }

    /// <summary>Weighs the leftover back in. May be called again as more comes back.</summary>
    /// <summary>Starts an empty draft ticket — its kind and line only (section 19.53).</summary>
    [HttpPost("start")]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> Start(
        [FromBody] StartIssueTicketRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.StartAsync(request, CurrentUserId(), Scope(), cancellationToken));
    }

    /// <summary>Keeps what is typed on a draft, without touching the store.</summary>
    [HttpPut("{id:int}/draft")]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> SaveDraft(
        int id,
        [FromBody] SaveIssueDraftRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.SaveDraftAsync(id, request, Scope(), cancellationToken));
    }

    /// <summary>Issues a draft: the material leaves the store.</summary>
    [HttpPost("{id:int}/issue")]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> Issue(
        int id,
        [FromBody] SaveIssueDraftRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.IssueDraftAsync(id, request, CurrentUserId(), Scope(), cancellationToken));
    }

    /// <summary>Deletes a draft nobody needs.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> DeleteDraft(int id, CancellationToken cancellationToken)
    {
        var deleted = await tickets.DeleteDraftAsync(id, Scope(), cancellationToken);
        return deleted.IsSuccess ? NoContent() : ToResponse(deleted);
    }

    [HttpPost("{id:int}/returns")]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> RecordReturns(
        int id,
        [FromBody] RecordReturnsRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(
            await tickets.RecordReturnsAsync(id, request, CurrentUserId(), Scope(), cancellationToken));
    }

    /// <summary>Puts the figures of an issued ticket right (section 19.81).</summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> Edit(
        int id,
        [FromBody] EditTicketRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.EditAsync(id, request, CurrentUserId(), Scope(), cancellationToken));
    }

    /// <summary>
    /// Cancels an open ticket issued by mistake; what is still out goes back (section 19.27).
    /// </summary>
    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = CanCancel)]
    public async Task<IActionResult> Cancel(
        int id,
        [FromBody] CancelTicketRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.CancelAsync(id, request, CurrentUserId(), Scope(), cancellationToken));
    }

    /// <summary>
    /// Closes the ticket. Whatever has not come back counts as used; what is left in each
    /// recycled container still out is said here (section 19.82).
    /// </summary>
    [HttpPost("{id:int}/close")]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> Close(
        int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CloseTicketRequest? request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.CloseAsync(id, CurrentUserId(), Scope(), cancellationToken, request));
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    /// <summary>
    /// The tickets this person may handle: the administrator any, each storekeeper his own
    /// kind to any line, one holding both roles either (section 19.38). An operator who is
    /// not a storekeeper issues to his own line only (section 19.60) — the extruder operator
    /// raw material and packing, the thermo operator packing.
    /// </summary>
    private IssueScope Scope()
    {
        if (User.IsInRole(RoleNames.Administrator))
        {
            return IssueScope.All;
        }

        var raw = User.IsInRole(RoleNames.InventoryManagerR);
        var packing = User.IsInRole(RoleNames.InventoryManagerP);
        if (raw || packing)
        {
            return raw && packing ? MaterialScope.All
                : raw ? MaterialScope.RawOnly
                : MaterialScope.PackingOnly;
        }

        var extruder = User.IsInRole(RoleNames.ExtruderOperator);
        if (extruder || User.IsInRole(RoleNames.ThermoOperator))
        {
            return new IssueScope(extruder ? MaterialScope.All : MaterialScope.PackingOnly, CurrentUserId());
        }

        // Anyone else may only read the list — the issuing endpoints refuse them by role.
        return IssueScope.All;
    }
}
