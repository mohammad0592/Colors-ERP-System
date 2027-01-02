using System.Security.Claims;
using Colors.Application.Features.Production;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// The recipe on the extruder, its settings preset, and the list of presets (specification
/// section 19.80). Setting the machine is the operator's own work, or the supervisor's.
/// </summary>
[ApiController]
[Route("api/production")]
[Authorize]
public class ExtruderSetupController(IExtruderSetupService setups) : ApiControllerBase
{
    private const string CanSet =
        $"{RoleNames.Administrator},{RoleNames.Supervisor},{RoleNames.ExtruderOperator}";

    [HttpGet("extruder-presets")]
    public async Task<IActionResult> GetPresets(CancellationToken cancellationToken)
    {
        return Ok(await setups.GetPresetsAsync(cancellationToken));
    }

    [HttpPost("extruder-presets")]
    [Authorize(Roles = CanSet)]
    public async Task<IActionResult> AddPreset(
        [FromBody] SaveExtruderPresetRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await setups.AddPresetAsync(request, CurrentUserId(), cancellationToken));
    }

    [HttpPut("extruder-presets/{id:int}")]
    [Authorize(Roles = CanSet)]
    public async Task<IActionResult> UpdatePreset(
        int id,
        [FromBody] SaveExtruderPresetRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await setups.UpdatePresetAsync(id, request, CurrentUserId(), cancellationToken));
    }

    [HttpDelete("extruder-presets/{id:int}")]
    [Authorize(Roles = CanSet)]
    public async Task<IActionResult> RemovePreset(int id, CancellationToken cancellationToken)
    {
        return ToResponse(await setups.RemovePresetAsync(id, cancellationToken));
    }

    [HttpGet("lines/{shiftLineId:int}/setup")]
    public async Task<IActionResult> GetLineSetup(int shiftLineId, CancellationToken cancellationToken)
    {
        return ToResponse(await setups.GetLineSetupAsync(shiftLineId, cancellationToken));
    }

    [HttpPut("lines/{shiftLineId:int}/recipe")]
    [Authorize(Roles = CanSet)]
    public async Task<IActionResult> SetRecipe(
        int shiftLineId,
        [FromBody] SetExtruderRecipeRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await setups.SetRecipeAsync(shiftLineId, request, CurrentUserId(), cancellationToken));
    }

    [HttpPut("lines/{shiftLineId:int}/preset")]
    [Authorize(Roles = CanSet)]
    public async Task<IActionResult> ChoosePreset(
        int shiftLineId,
        [FromBody] ChooseExtruderPresetRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await setups.ChoosePresetAsync(shiftLineId, request, CurrentUserId(), cancellationToken));
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
}
