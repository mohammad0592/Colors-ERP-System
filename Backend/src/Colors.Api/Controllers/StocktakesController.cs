using System.Security.Claims;
using Colors.Application.Features.Stocktaking;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// Counting the warehouse's rolls, bags and pallets (specification section 19.66). The
/// stocktaker scans; the administrator opens the count, reviews it and applies it.
/// </summary>
[ApiController]
[Route("api/stocktakes")]
[Authorize(Roles = CanCount)]
public class StocktakesController(IStocktakeService stocktakes) : ApiControllerBase
{
    private const string CanCount = $"{RoleNames.Administrator},{RoleNames.Stocktaker}";

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken) =>
        Ok(await stocktakes.GetAllAsync(cancellationToken));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.GetAsync(id, cancellationToken));

    /// <summary>Opens a count. Between shifts only.</summary>
    [HttpPost]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Start(CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.StartAsync(CurrentUserId(), cancellationToken));

    [HttpPost("{id:int}/scans")]
    public async Task<IActionResult> Scan(int id, [FromBody] StocktakeScanRequest request, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.ScanAsync(id, request, CurrentUserId(), cancellationToken));

    [HttpPost("{id:int}/recounts")]
    public async Task<IActionResult> StartRecount(int id, [FromBody] StocktakeScanRequest request, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.StartRecountAsync(id, request, CurrentUserId(), cancellationToken));

    [HttpDelete("{id:int}/scans/{scanId:int}")]
    public async Task<IActionResult> RemoveScan(int id, int scanId, CancellationToken cancellationToken)
    {
        var removed = await stocktakes.RemoveScanAsync(id, scanId, cancellationToken);
        return removed.IsSuccess ? NoContent() : ToResponse(removed);
    }

    [HttpGet("{id:int}/review")]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Review(int id, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.ReviewAsync(id, cancellationToken));

    [HttpPost("{id:int}/apply")]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Apply(int id, [FromBody] ApplyStocktakeRequest request, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.ApplyAsync(id, request, CurrentUserId(), cancellationToken));

    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Cancel(int id, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.CancelAsync(id, CurrentUserId(), cancellationToken));

    [HttpGet("{id:int}/excel")]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Excel(int id, CancellationToken cancellationToken)
    {
        var file = await stocktakes.ExcelAsync(id, cancellationToken);
        if (!file.IsSuccess)
        {
            return ToResponse(file);
        }

        return File(
            file.Value!,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Stocktake {id}.xlsx");
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
}
