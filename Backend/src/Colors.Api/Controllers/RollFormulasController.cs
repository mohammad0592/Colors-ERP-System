using System.Security.Claims;
using Colors.Application.Features.Recipes;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// The roll formulas (specification section 19.52), on their own tab of Master Data. Written
/// by the administrator or the supervisor — the supervisor runs the mix, and is the one who
/// knows when the factory changes it.
/// </summary>
[ApiController]
[Route("api/roll-formulas")]
[Authorize(Roles = CanWrite)]
public class RollFormulasController(IRollFormulaService formulas) : ApiControllerBase
{
    private const string CanWrite = $"{RoleNames.Administrator},{RoleNames.Supervisor}";

    [HttpGet]
    public async Task<IActionResult> GetCurrent(CancellationToken cancellationToken)
    {
        return Ok(await formulas.GetCurrentAsync(cancellationToken));
    }

    /// <summary>Every version of one main recipe in one colour, newest first.</summary>
    [HttpGet("history")]
    public async Task<IActionResult> GetHistory(
        [FromQuery] int recipeFamilyId,
        [FromQuery] int colorId,
        CancellationToken cancellationToken)
    {
        return Ok(await formulas.GetHistoryAsync(recipeFamilyId, colorId, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> Save(
        [FromBody] SaveRollFormulaRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await formulas.SaveAsync(request, CurrentUserId(), cancellationToken));
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
}
