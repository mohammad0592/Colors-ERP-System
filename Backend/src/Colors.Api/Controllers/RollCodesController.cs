using Colors.Application.Features.MasterData;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// The factory's general codes for kinds of roll — a main recipe in a colour (specification
/// section 19.55). Read by anyone signed in; written by the administrator.
/// </summary>
[ApiController]
[Route("api/roll-codes")]
[Authorize]
public class RollCodesController(IRollGeneralCodeService codes) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        return Ok(await codes.GetAllAsync(cancellationToken));
    }

    [HttpPost]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Create(
        [FromBody] SaveRollGeneralCodeRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await codes.CreateAsync(request, cancellationToken));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] SaveRollGeneralCodeRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await codes.UpdateAsync(id, request, cancellationToken));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = RoleNames.Administrator)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await codes.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : ToResponse(result, nameof(RollGeneralCodeDto));
    }
}
