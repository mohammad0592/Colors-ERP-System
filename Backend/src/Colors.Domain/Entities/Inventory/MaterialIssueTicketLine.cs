using Colors.Domain.Entities.MasterData;

namespace Colors.Domain.Entities.Inventory;

/// <summary>
/// One material on a ticket (specification section 7).
///
/// Both quantities are <b>weighed</b>, which is what makes the numbers real rather
/// than remembered.
/// </summary>
public class MaterialIssueTicketLine
{
    public int Id { get; set; }

    public int TicketId { get; set; }

    public MaterialIssueTicket Ticket { get; set; } = null!;

    public int MaterialId { get; set; }

    public Material Material { get; set; } = null!;

    /// <summary>What left the store, in the material's base unit.</summary>
    public decimal IssuedQuantity { get; set; }

    /// <summary>
    /// What came back, weighed at the end of the shift. Zero until the leftover is
    /// returned, which is the normal state of an open ticket.
    /// </summary>
    public decimal ReturnedQuantity { get; set; }

    /// <summary>
    /// What was actually used. Calculated, never stored — it is derivable from the
    /// two weighings, and a third column could only ever disagree with them.
    /// </summary>
    public decimal NetUsed => IssuedQuantity - ReturnedQuantity;

    // Packing is recorded by both its count and its weight (specification section 19.39):
    // seven plastic hoods, 2 kg. One of the two is required — the weight for a material
    // issued by weight, the count for any other — and it is also the quantity above, the
    // figure the store moves by. The other is kept beside it when somebody gives it.
    // Raw material is weighed only, so on its lines both stay empty.

    public decimal? IssuedCount { get; set; }

    public decimal? IssuedWeight { get; set; }

    public decimal? ReturnedCount { get; set; }

    public decimal? ReturnedWeight { get; set; }

    /// <summary>
    /// The containers recycled material on this line was taken from (section 19.48). Empty
    /// for every other material, which leaves the store as one weighed pile.
    /// </summary>
    public List<RecycledContainerDraw> Draws { get; set; } = [];

    /// <summary>
    /// Puts the figures right after the ticket was issued (section 19.81), and says what that
    /// gives back to the store: above zero when less was used than the ticket said, below
    /// when more was. One figure out of the two weighings, so that 100 out corrected to 120
    /// with 20 more back moves nothing — a store holding less than 20 is not in the way.
    /// </summary>
    public decimal Correct(TicketFigures issued, TicketFigures returned)
    {
        var usedBefore = NetUsed;

        IssuedQuantity = issued.Quantity;
        IssuedCount = issued.Count;
        IssuedWeight = issued.Weight;
        ReturnedQuantity = returned.Quantity;
        ReturnedCount = returned.Count;
        ReturnedWeight = returned.Weight;

        return usedBefore - NetUsed;
    }
}

/// <summary>
/// One end of a ticket line: what the store moves by, and packing's count and weight
/// (section 19.39), which are empty on raw material.
/// </summary>
public sealed record TicketFigures(decimal Quantity, decimal? Count = null, decimal? Weight = null);
