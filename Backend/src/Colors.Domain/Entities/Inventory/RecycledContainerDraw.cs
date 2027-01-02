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

    /// <summary>
    /// Kilograms that went out in it: everything that was in the container (section 19.82).
    /// Part of it only on tickets from before containers were issued whole.
    /// </summary>
    public decimal Weight { get; set; }

    /// <summary>
    /// What was left in it when it was weighed back in, zero when it came back empty. Null
    /// while it is still out, and on tickets closed before this was asked.
    /// </summary>
    public decimal? ReturnedWeight { get; set; }

    /// <summary>
    /// The same container with what was left in it, under its new code and label. Null when
    /// it came back empty.
    /// </summary>
    public int? LeftoverContainerId { get; set; }

    public RecycledContainer? LeftoverContainer { get; set; }
}
