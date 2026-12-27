using Colors.Domain.Entities.Inventory;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Shifts;
using Colors.Domain.Entities.Stocktaking;

namespace Colors.Domain.Entities.Production;

/// <summary>
/// One container of recycled material, with its own label (specification section 19.48).
///
/// The recycler fills containers as it runs, so it records them one at a time — colour and
/// weight — rather than one figure at the end of the shift. Each container is a thing on
/// the floor with a code on it: it is issued by scanning that code, part of it may be
/// taken and the rest left in it, and its label says what is in it.
///
/// <b>The scrap going in is still not weighed</b> (section 11): it sits in two silos and is
/// drawn out to be ground, so there is no moment when a shift's scrap is on a scale.
///
/// A container comes from one of three places, and exactly one is set:
/// <see cref="ShiftLineId"/> when the recycler filled it, <see cref="ReturnedFromTicketId"/>
/// when it holds recycled material left over from an issue ticket and weighed back in,
/// <see cref="CountedAtStocktakeId"/> when a stocktake found the material in no container
/// and gave it one (section 19.75).
/// Rows recorded before containers existed carry a shift line, no colour and no code; they
/// stay as the record of what those shifts produced.
/// </summary>
public class RecycledContainer
{
    public int Id { get; set; }

    /// <summary>The recycling line's part of the shift that filled it. Null for a leftover.</summary>
    public int? ShiftLineId { get; set; }

    public ShiftLine? ShiftLine { get; set; }

    /// <summary>The ticket whose leftover this is. Null for one the recycler filled.</summary>
    public int? ReturnedFromTicketId { get; set; }

    public MaterialIssueTicket? ReturnedFromTicket { get; set; }

    /// <summary>
    /// The stocktake that found it standing in the store with no label (section 19.75). It
    /// has its code at once, so the label can be stuck on, but nothing is in the store until
    /// the stocktake is applied: until then <see cref="RemainingWeight"/> is zero.
    /// </summary>
    public int? CountedAtStocktakeId { get; set; }

    public Stocktake? CountedAtStocktake { get; set; }

    /// <summary>The colour of what is in it. Empty only on records from before containers.</summary>
    public int? ColorId { get; set; }

    public Color? Color { get; set; }

    /// <summary>
    /// The material its weight is stocked as — white recycle, black, or the general one
    /// (section 19.72). Kept on the container rather than worked out from its colour each
    /// time: the ledger was posted to this one, and has to be moved back out of this one.
    /// </summary>
    public int? MaterialId { get; set; }
    public Material? Material { get; set; }

    /// <summary>What was put in it, in kilograms — what the recycler produced.</summary>
    public decimal Weight { get; set; }

    /// <summary>
    /// What is still in it, in kilograms. Goes down as it is issued and up when an issue
    /// is cancelled. The remaining weights of a material's containers together are always
    /// what the ledger says the store holds of it.
    /// </summary>
    public decimal RemainingWeight { get; set; }

    /// <summary>
    /// What stocktakes have added to it, or taken off when it was not found or weighed less
    /// (section 19.75). Apart from <see cref="Weight"/>, which is what the recycler made on
    /// a shift and stays so in the reports, whatever is counted months later.
    /// </summary>
    public decimal StocktakeChange { get; set; }

    public int RecordedByUserId { get; set; }

    public DateTimeOffset RecordedAt { get; set; }

    public string? Notes { get; set; }

    /// <summary>The last correction of its weight or colour, and who made it.</summary>
    public int? EditedByUserId { get; set; }

    public DateTimeOffset? EditedAt { get; set; }

    /// <summary>What has been issued out of it.</summary>
    public decimal Taken => Weight + StocktakeChange - RemainingWeight;
}
