using System.Security.Claims;
using Colors.Application.Features.Quality;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// Quality Control (specification section 19.46): the rolls in the thermo, the samples
/// taken of them, and each product's weight range.
/// </summary>
[ApiController]
[Route("api/quality")]
[Authorize]
public class QualityController(IQualityService quality) : ApiControllerBase
{
    // Quality Control's own work; the supervisor and the administrator may do it too.
    private const string CanSample =
        $"{RoleNames.Administrator},{RoleNames.Supervisor},{RoleNames.QualityController}";

    /// <summary>The rolls in the machine, and those out of it on the open shift.</summary>
    [HttpGet("board")]
    [Authorize(Roles = CanSample)]
    public async Task<IActionResult> GetBoard(CancellationToken cancellationToken)
    {
        return Ok(await quality.GetBoardAsync(cancellationToken));
    }

    /// <summary>A sample of a roll still in the machine.</summary>
    [HttpPost("runs/{runId:int}/samples")]
    [Authorize(Roles = CanSample)]
    public async Task<IActionResult> TakeSample(
        int runId,
        [FromBody] TakeSampleRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await quality.TakeSampleAsync(runId, request, CurrentUserId(), cancellationToken));
    }

    /// <summary>Every product's piece-weight range, for Master Data and the sample dialog.</summary>
    [HttpGet("ranges")]
    [Authorize(Roles = CanSample)]
    public async Task<IActionResult> GetRanges(CancellationToken cancellationToken)
    {
        return Ok(await quality.GetRangesAsync(cancellationToken));
    }

    /// <summary>A product's range. Master data, so the administrator's.</summary>
    [HttpPut("ranges/{productId:int}")]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> SaveRange(
        int productId,
        [FromBody] SaveQualityRangeRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await quality.SaveRangeAsync(productId, request, cancellationToken));
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
}
