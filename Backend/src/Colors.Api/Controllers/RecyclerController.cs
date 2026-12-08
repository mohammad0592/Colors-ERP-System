using System.Security.Claims;
using Colors.Application.Common.Models;
using Colors.Application.Features.Recycler;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// The recycler and its containers (specification sections 11 and 19.48).
///
/// Containers are recorded by the Recycler Operator as they are filled. Reading is open
/// wider: the supervisor closing a shift and the storekeeper issuing recycled material
/// both need to see them.
/// </summary>
[ApiController]
[Route("api/recycler")]
[Authorize]
public class RecyclerController(IRecyclerService recycler) : ApiControllerBase
{
    private const string CanRecord = $"{RoleNames.Administrator},{RoleNames.RecyclerOperator}";

    // A container's weight or colour put right: the operator who filled it, or the
    // supervisor (section 19.48). The audit log keeps every change.
    private const string CanCorrect =
        $"{RoleNames.Administrator},{RoleNames.Supervisor},{RoleNames.RecyclerOperator}";

    /// <summary>The containers the recycler filled, newest first, a page at a time.</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] int? shiftReportId = null,
        [FromQuery] string? after = null,
        [FromQuery] int size = PageRequest.DefaultSize,
        CancellationToken cancellationToken = default)
    {
        return Ok(await recycler.GetAllAsync(
            shiftReportId, new PageRequest(after, size), cancellationToken));
    }

    /// <summary>Every container, leftovers too — the store's view, by colour or code.</summary>
    [HttpGet("containers")]
    public async Task<IActionResult> GetContainers(
        [FromQuery] bool inStoreOnly = true,
        [FromQuery] int? colorId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? after = null,
        [FromQuery] int size = PageRequest.DefaultSize,
        CancellationToken cancellationToken = default)
    {
        return Ok(await recycler.GetContainersAsync(
            new RecycledContainerFilter(inStoreOnly, colorId, search),
            new PageRequest(after, size),
            cancellationToken));
    }

    /// <summary>The recycled material in the store, colour by colour.</summary>
    [HttpGet("stock")]
    public async Task<IActionResult> GetStock(CancellationToken cancellationToken)
    {
        return Ok(await recycler.GetStockAsync(cancellationToken));
    }

    /// <summary>A container by its id, as a draft ticket names it (section 19.53).</summary>
    [HttpGet("containers/{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
    {
        return ToResponse(await recycler.GetByIdAsync(id, cancellationToken));
    }

    /// <summary>A container by the code on its label, as scanned at the store.</summary>
    [HttpGet("containers/by-code/{code}")]
    public async Task<IActionResult> GetByCode(string code, CancellationToken cancellationToken)
    {
        return ToResponse(await recycler.GetByCodeAsync(code, cancellationToken));
    }

    /// <summary>The form for one line of a shift, with the containers it has filled so far.</summary>
    [HttpGet("draft/{shiftLineId:int}")]
    public async Task<IActionResult> GetDraft(int shiftLineId, CancellationToken cancellationToken)
    {
        return ToResponse(await recycler.GetDraftAsync(shiftLineId, cancellationToken));
    }

    /// <summary>Records a container, gives it its code and adds it to the store — all, or none.</summary>
    [HttpPost("containers")]
    [Authorize(Roles = CanRecord)]
    public async Task<IActionResult> AddContainer(
        [FromBody] AddRecycledContainerRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await recycler.AddAsync(request, CurrentUserId(), cancellationToken));
    }

    /// <summary>Corrects a container's weight or colour.</summary>
    [HttpPut("containers/{id:int}")]
    [Authorize(Roles = CanCorrect)]
    public async Task<IActionResult> UpdateContainer(
        int id,
        [FromBody] UpdateRecycledContainerRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await recycler.UpdateAsync(id, request, CurrentUserId(), cancellationToken));
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
}
