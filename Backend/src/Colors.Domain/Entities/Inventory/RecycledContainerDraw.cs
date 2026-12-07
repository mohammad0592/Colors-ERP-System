using Colors.Domain.Entities.Production;

namespace Colors.Domain.Entities.Inventory;

/// <summary>
/// Recycled material taken out of one container for one ticket (specification section 19.48).
///
/// The ticket line still says how much recycled material left the store; this says which
/// containers it came from and how much from each, so a container half used stays in the
/// store with the rest, and a ticket cancelled by mistake puts the material back where it
/// was taken from.
/// </summary>
public class RecycledContainerDraw
{
    public int Id { get; set; }

    public int TicketLineId { get; set; }

    public MaterialIssueTicketLine TicketLine { get; set; } = null!;

    public int ContainerId { get; set; }

    public RecycledContainer Container { get; set; } = null!;

    /// <summary>Kilograms taken out of the container.</summary>
    public decimal Weight { get; set; }
}
