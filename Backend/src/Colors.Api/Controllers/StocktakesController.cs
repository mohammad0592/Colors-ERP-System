using System.Security.Claims;
using Colors.Application.Features.Stocktaking;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// Counting the warehouse's rolls, bags and pallets (specification section 19.66), and its
/// containers of recycled material (section 19.75). The stocktaker scans; the administrator opens the count, reviews it and applies it.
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

    /// <summary>Everything counted in it, for the list of counted stock.</summary>
    [HttpGet("{id:int}/scans")]
    public async Task<IActionResult> GetScans(int id, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.GetScansAsync(id, cancellationToken));

    /// <summary>Opens a count of what is chosen. Between shifts only.</summary>
    [HttpPost]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Start([FromBody] StartStocktakeRequest request, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.StartAsync(request, CurrentUserId(), cancellationToken));

    [HttpPost("{id:int}/scans")]
    public async Task<IActionResult> Scan(int id, [FromBody] StocktakeScanRequest request, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.ScanAsync(id, request, CurrentUserId(), cancellationToken));

    /// <summary>What a scanned container of recycled material weighed.</summary>
    [HttpPut("{id:int}/scans/{scanId:int}/weight")]
    public async Task<IActionResult> SetWeight(
        int id, int scanId, [FromBody] StocktakeWeightRequest request, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.SetWeightAsync(id, scanId, request, cancellationToken));

    /// <summary>Recycled material found with no label: a container and its code.</summary>
    [HttpPost("{id:int}/containers")]
    public async Task<IActionResult> AddContainer(
        int id, [FromBody] StocktakeContainerRequest request, CancellationToken cancellationToken) =>
        ToResponse(await stocktakes.AddContainerAsync(id, request, CurrentUserId(), cancellationToken));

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
