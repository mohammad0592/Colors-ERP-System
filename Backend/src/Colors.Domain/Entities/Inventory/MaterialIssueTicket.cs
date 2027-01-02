using Colors.Domain.Entities.Shifts;
using Colors.Domain.Enums;

namespace Colors.Domain.Entities.Inventory;

/// <summary>
/// Material leaving the store for a line (specification section 7).
///
/// This is the heart of the waste control, and it exists because of one sentence from
/// the owner: <i>"the workers are not careful about the material."</i> Material out is
/// weighed, leftover back is weighed, and the difference is what was really used —
/// not what somebody remembers using.
/// </summary>
public class MaterialIssueTicket
{
    public int Id { get; set; }

    /// <summary>The number printed on the paper ticket the worker carries.</summary>
    public int TicketNumber { get; set; }

    /// <summary>
    /// The line the material is going to, during which shift. One foreign key answers
    /// which line, which shift and which day.
    /// </summary>
    public int ShiftLineId { get; set; }

    public ShiftLine ShiftLine { get; set; } = null!;

    // BatchId arrives in phase 8, when batches exist. The ticket names the batch and
    // not the recipe: the batch is enough (batch -> rolls -> recipe) and storing the
    // recipe here as well would let the two disagree.

    /// <summary>The inventory manager who issued it.</summary>
    public int IssuedByUserId { get; set; }

    public IssueTicketStatus Status { get; set; } = IssueTicketStatus.Open;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public int? ClosedByUserId { get; set; }

    public string? Notes { get; set; }

    /// <summary>
    /// Why a ticket issued by mistake was cancelled (specification section 19.27). When and
    /// by whom are <see cref="ClosedAt"/> and <see cref="ClosedByUserId"/>: cancelling ends
    /// the ticket, as closing does.
    /// </summary>
    public string? CancellationReason { get; set; }

    /// <summary>
    /// The last time a figure on it was put right after it was issued, and by whom
    /// (section 19.81). Shown on the ticket: its figures are the waste control, so one that
    /// is not what was first written down says so.
    /// </summary>
    public int? EditedByUserId { get; set; }

    public DateTimeOffset? EditedAt { get; set; }

    public List<MaterialIssueTicketLine> Lines { get; set; } = [];

    /// <summary>
    /// Packing rather than raw material (section 19.38). Chosen when the ticket is started,
    /// before anything is on it (section 19.53), so it is kept rather than read off the lines.
    /// </summary>
    public bool IsPacking { get; set; }

    /// <summary>
    /// What is typed on a draft so far (section 19.53). Kept apart from <see cref="Lines"/>,
    /// which say what left the store: a draft has taken nothing, and nothing that adds up
    /// what was issued — the stock, the reports, the shift's checks — ever sees it.
    /// </summary>
    public List<MaterialIssueDraftLine> DraftLines { get; set; } = [];
}
