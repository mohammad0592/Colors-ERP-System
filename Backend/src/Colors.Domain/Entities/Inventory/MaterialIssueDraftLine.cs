using Colors.Domain.Entities.MasterData;

namespace Colors.Domain.Entities.Inventory;

/// <summary>
/// One material typed on a draft ticket, not yet issued (specification section 19.53). The
/// figures are as the storekeeper typed them; they are checked, and the store moved, only
/// when the ticket is issued.
/// </summary>
public class MaterialIssueDraftLine
{
    public int Id { get; set; }

    public int TicketId { get; set; }

    public int MaterialId { get; set; }

    public Material Material { get; set; } = null!;

    /// <summary>Raw material's weight; for packing, the plain quantity when that is all given.</summary>
    public decimal Quantity { get; set; }

    /// <summary>Packing's count and weight (section 19.39), as typed.</summary>
    public decimal? Count { get; set; }

    public decimal? Weight { get; set; }

    /// <summary>
    /// Recycled material's containers and the kilograms from each (section 19.48), as
    /// "containerId:weight" pairs separated by semicolons. Nothing is taken out of them until
    /// the ticket is issued.
    /// </summary>
    public string? Containers { get; set; }
}
