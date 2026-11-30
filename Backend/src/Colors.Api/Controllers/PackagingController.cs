using Colors.Application.Features.Packaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// The packing given to the lines (specification sections 10 and 19.38).
///
/// Read only. Packing leaves the store on a packing ticket from Inventory Manager - P —
/// Material Issue is where it is written — and the line only sees what it was given.
/// Open to anyone signed in, as the line's other records are.
/// </summary>
[ApiController]
[Route("api/packaging")]
[Authorize]
public class PackagingController(IPackagingService packaging) : ApiControllerBase
{
    /// <summary>The running shift's packing lines, with what each has been given so far.</summary>
    [HttpGet("current")]
    public async Task<IActionResult> GetCurrent(CancellationToken cancellationToken)
    {
        return Ok(await packaging.GetCurrentAsync(cancellationToken));
    }

    /// <summary>What one line of a shift was given.</summary>
    [HttpGet("lines/{shiftLineId:int}")]
    public async Task<IActionResult> GetForLine(int shiftLineId, CancellationToken cancellationToken)
    {
        return ToResponse(await packaging.GetForLineAsync(shiftLineId, cancellationToken));
    }
}
