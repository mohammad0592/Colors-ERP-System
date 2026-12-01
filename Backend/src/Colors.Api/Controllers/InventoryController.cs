using System.Security.Claims;
using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;
using Colors.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Colors.Api.Controllers;

/// <summary>
/// The store — what is in it, what moved, and the two ways stock goes up
/// (specification section 6).
///
/// Reading is open to any signed-in worker: an operator about to start a batch needs
/// to know whether the material is there. Receiving belongs to the Inventory Manager.
/// Adjusting belongs to the Supervisor, because it overrides what the ledger says —
/// and section 6 is explicit that the supervisor fixes a wrong balance on the tablet
/// rather than going to find an administrator.
/// </summary>
[ApiController]
[Route("api/inventory")]
[Authorize]
public class InventoryController(
    IInventoryService inventory,
    IProducedStockService produced) : ApiControllerBase
{
    // Each storekeeper receives his own kind of material (section 19.37); which kind is
    // checked on the material itself, below.
    private const string CanReceive =
        $"{RoleNames.Administrator},{RoleNames.InventoryManagerP},{RoleNames.InventoryManagerR}";
    private const string CanAdjust = $"{RoleNames.Administrator},{RoleNames.Supervisor}";

    // Who may see the materials in the store (sections 19.32 and 19.37). Listed rather than
    // "all but one", so a job added later sees nothing until it is given it. Each is cut
    // down below to the kind he deals with.
    private const string CanSeeMaterials =
        $"{RoleNames.Administrator},{RoleNames.Supervisor},"
        + $"{RoleNames.InventoryManagerP},{RoleNames.InventoryManagerR},"
        + $"{RoleNames.ExtruderOperator},{RoleNames.RecyclerOperator},{RoleNames.ThermoOperator}";

    // The raw material goes into the extruder's mixer. The thermo operator and the packing
    // storekeeper have nothing to do with it.
    private static readonly string[] SeeRawMaterial =
    [
        RoleNames.Administrator,
        RoleNames.Supervisor,
        RoleNames.InventoryManagerR,
        RoleNames.ExtruderOperator,
        RoleNames.RecyclerOperator,
    ];

    // The packing — bags, wooden pallets, consumables. The raw storekeeper's store is the
    // raw material and nothing else.
    private static readonly string[] SeePackingMaterial =
    [
        RoleNames.Administrator,
        RoleNames.Supervisor,
        RoleNames.InventoryManagerP,
        RoleNames.ExtruderOperator,
        RoleNames.RecyclerOperator,
        RoleNames.ThermoOperator,
    ];

    // The rolls: everyone with a part of the store but the raw storekeeper (section 19.37).
    private static readonly string[] SeeRolls =
    [
        RoleNames.Administrator,
        RoleNames.Supervisor,
        RoleNames.InventoryManagerP,
        RoleNames.ExtruderOperator,
        RoleNames.ThermoOperator,
        RoleNames.RecyclerOperator,
    ];

    // Who may see the bags and pallets in the store: not the extruder operator, whose line
    // makes rolls and never touches a bag (section 19.32), nor the raw storekeeper. A man
    // who also holds another role sees them through that.
    private static readonly string[] SeeBagsAndPallets =
    [
        RoleNames.Administrator,
        RoleNames.Supervisor,
        RoleNames.InventoryManagerP,
        RoleNames.ThermoOperator,
        RoleNames.RecyclerOperator,
    ];

    [HttpGet]
    [Authorize(Roles = CanSeeMaterials)]
    public async Task<IActionResult> GetStock(
        [FromQuery] bool belowMinimumOnly = false,
        CancellationToken cancellationToken = default)
    {
        return Ok(await inventory.GetStockAsync(belowMinimumOnly, SeenScope(), cancellationToken));
    }

    /// <summary>
    /// Rolls, bags and pallets in one list. Each kind to the jobs that deal with it
    /// (sections 19.32 and 19.37) — Trace a label still answers anybody about a label in
    /// his hand.
    /// </summary>
    [HttpGet("produced")]
    public async Task<IActionResult> GetProduced(
        [FromQuery] string? kind = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] bool availableOnly = false,
        [FromQuery] string? after = null,
        [FromQuery] int size = PageRequest.DefaultSize,
        CancellationToken cancellationToken = default)
    {
        if (!MaySee(kind))
        {
            return Forbid();
        }

        return Ok(await produced.GetAsync(
            kind, status, search, availableOnly, new PageRequest(after, size), cancellationToken));
    }

    /// <summary>The statuses the produced-stock list can be filtered by (section 19.41).</summary>
    [HttpGet("produced/statuses")]
    public IActionResult GetProducedStatuses([FromQuery] string? kind = null)
    {
        return MaySee(kind) ? Ok(produced.GetStatuses(kind)) : Forbid();
    }

    /// <summary>Each kind to the jobs that deal with it (sections 19.32 and 19.37).</summary>
    private bool MaySee(string? kind)
    {
        var rollsOnly = string.Equals(kind?.Trim(), "Roll", StringComparison.OrdinalIgnoreCase);
        return SeeRolls.Any(User.IsInRole) && (rollsOnly || SeeBagsAndPallets.Any(User.IsInRole));
    }

    /// <summary>Everything printed on the label for one barcode.</summary>
    [HttpGet("produced/label/{barcode}")]
    public async Task<IActionResult> GetLabel(string barcode, CancellationToken cancellationToken)
    {
        return ToResponse(await produced.GetLabelAsync(barcode, cancellationToken));
    }

    /// <summary>
    /// A whole run's labels in one call. A POST because a thermo run can make a couple
    /// of hundred bags, and that many codes in a query string is a length limit waiting
    /// to be hit.
    /// </summary>
    [HttpPost("produced/labels")]
    public async Task<IActionResult> GetLabels(
        [FromBody] LabelSheetRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await produced.GetLabelsAsync(request.Barcodes, cancellationToken));
    }

    /// <summary>The units a material may be received in — pallet, bag, kilogram.</summary>
    [HttpGet("materials/{materialId:int}/units")]
    [Authorize(Roles = CanSeeMaterials)]
    public async Task<IActionResult> GetReceivingUnits(
        int materialId,
        CancellationToken cancellationToken)
    {
        return ToResponse(await inventory.GetReceivingUnitsAsync(materialId, cancellationToken));
    }

    [HttpGet("movements")]
    [Authorize(Roles = CanSeeMaterials)]
    public async Task<IActionResult> GetMovements(
        [FromQuery] int? materialId = null,
        [FromQuery] MaterialScope scope = MaterialScope.All,
        [FromQuery] string? after = null,
        [FromQuery] int size = PageRequest.DefaultSize,
        CancellationToken cancellationToken = default)
    {
        // The screen asks for the section it shows; a storekeeper who sees one kind only
        // gets his own kind whatever was asked (section 19.37).
        var seen = SeenScope();
        var effective = seen == MaterialScope.All ? scope : seen;

        return Ok(await inventory.GetMovementsAsync(
            materialId, effective, new PageRequest(after, size), cancellationToken));
    }

    [HttpPost("receive")]
    [Authorize(Roles = CanReceive)]
    public async Task<IActionResult> Receive(
        [FromBody] ReceiveMaterialRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await inventory.ReceiveAsync(request, CurrentUserId(), ReceivedScope(), cancellationToken));
    }

    /// <summary>
    /// Takes back a delivery booked by mistake (section 19.27). It overrides what was booked,
    /// so it is the supervisor's, as adjusting is.
    /// </summary>
    [HttpPost("movements/{id:int}/reverse")]
    [Authorize(Roles = CanAdjust)]
    public async Task<IActionResult> ReverseDelivery(
        int id,
        [FromBody] ReverseDeliveryRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(
            await inventory.ReverseDeliveryAsync(id, request, CurrentUserId(), cancellationToken),
            "MaterialInventoryMovement");
    }

    /// <summary>Corrects a balance after a stock count. Always with a reason.</summary>
    [HttpPost("adjust")]
    [Authorize(Roles = CanAdjust)]
    public async Task<IActionResult> Adjust(
        [FromBody] AdjustStockRequest request,
        CancellationToken cancellationToken)
    {
        return ToResponse(await inventory.AdjustAsync(request, CurrentUserId(), cancellationToken));
    }

    /// <summary>Who is acting. From the token, never from the body.</summary>
    private int CurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    /// <summary>The materials this person sees: raw, packing, or both.</summary>
    private MaterialScope SeenScope()
    {
        var raw = SeeRawMaterial.Any(User.IsInRole);
        var packing = SeePackingMaterial.Any(User.IsInRole);
        return raw && packing ? MaterialScope.All
            : raw ? MaterialScope.RawOnly
            : MaterialScope.PackingOnly;
    }

    /// <summary>
    /// The materials this person may receive: the administrator any, each storekeeper his
    /// own kind, and one holding both roles any (section 19.37).
    /// </summary>
    private MaterialScope ReceivedScope()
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
