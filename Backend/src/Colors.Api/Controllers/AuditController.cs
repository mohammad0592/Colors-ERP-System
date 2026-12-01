using Colors.Application.Common.Models;
using Colors.Application.Features.Audit;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// The audit log (specification section 15).
///
/// The administrator's alone: he answers for the system (19.31). Read-only — there is no endpoint to write a line, and none to remove one.
/// </summary>
[ApiController]
[Route("api/audit")]
[Authorize(Roles = RoleNames.Administrator)]
public class AuditController(IAuditService audit) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] int? shiftReportId = null,
        [FromQuery] string? objectType = null,
        [FromQuery] bool refusalsOnly = false,
        [FromQuery] string? after = null,
        [FromQuery] int size = PageRequest.DefaultSize,
        CancellationToken cancellationToken = default)
    {
        // Comma separated, because one thing on the floor is several names in the log —
        // a reversal is against the entity, a refused scan against what the screen asked
        // for.
        var types = objectType?.Split(',', StringSplitOptions.RemoveEmptyEntries
                                            | StringSplitOptions.TrimEntries);

        return Ok(await audit.GetAsync(
            shiftReportId, types, refusalsOnly, new PageRequest(after, size), cancellationToken));
    }
}
