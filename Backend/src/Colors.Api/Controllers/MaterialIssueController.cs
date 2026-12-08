using System.Security.Claims;
using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Application.Features.MaterialIssue;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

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
    // (sections 19.37 and 19.38). Which kind each may touch is checked on the ticket.
    private const string CanIssue =
        $"{RoleNames.Administrator},{RoleNames.InventoryManagerR},{RoleNames.InventoryManagerP}";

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
        return Ok(await tickets.GetAllAsync(
            shiftReportId, openOnly, scope, new PageRequest(after, size), cancellationToken));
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

    /// <summary>Closes the ticket. Whatever has not come back counts as used.</summary>
    [HttpPost("{id:int}/close")]
    [Authorize(Roles = CanIssue)]
    public async Task<IActionResult> Close(int id, CancellationToken cancellationToken)
    {
        return ToResponse(await tickets.CloseAsync(id, CurrentUserId(), Scope(), cancellationToken));
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    /// <summary>
    /// The kind of ticket this person may handle: the administrator either, each
    /// storekeeper his own, one holding both roles either (section 19.38).
    /// </summary>
    private MaterialScope Scope()
    {
        if (User.IsInRole(RoleNames.Administrator))
        {
            return MaterialScope.All;
        }

        var raw = User.IsInRole(RoleNames.InventoryManagerR);
        var packing = User.IsInRole(RoleNames.InventoryManagerP);
        return raw && packing ? MaterialScope.All
            : raw ? MaterialScope.RawOnly
            : MaterialScope.PackingOnly;
    }
}
