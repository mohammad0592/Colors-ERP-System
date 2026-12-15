using Colors.Application.Common.Models;
using Colors.Application.Features.Inventory;

namespace Colors.Application.Features.MaterialIssue;

// Shapes crossing the API for issue tickets. Specification sections 7 and 19.38.
//
// A ticket carries raw material or packing, never both: the two come from different
// storekeepers, and only the raw ones feed the waste control.

public sealed record IssueTicketLineDto(
    int Id,
    int MaterialId,
    string MaterialCode,
    string MaterialName,
    string BaseUnitSymbol,
    decimal IssuedQuantity,
    decimal ReturnedQuantity,
    // Issued minus returned — what was really used. Calculated, never stored.
    decimal NetUsed,
    // Packing's count and weight, out and back (section 19.39). Empty on raw material.
    decimal? IssuedCount = null,
    decimal? IssuedWeight = null,
    decimal? ReturnedCount = null,
    decimal? ReturnedWeight = null,
    bool WeighedWhenIssued = false,
    // Recycled material only (section 19.48): the material it is, so the screens ask for
    // containers rather than a weight; the containers it was taken from; and the
    // containers its leftover was weighed back into, each with its own label.
    bool IsRecycled = false,
    IReadOnlyList<TicketContainerDto>? TakenFrom = null,
    IReadOnlyList<TicketContainerDto>? LeftoverInto = null,
    // Recycled material of one colour (section 19.72): its leftover is that colour, unasked.
    int? RecycledColorId = null);

/// <summary>A recycled container on a ticket, and the kilograms that went with it (section 19.48).</summary>
public sealed record TicketContainerDto(
    int ContainerId,
    string Barcode,
    string? ColorName,
    decimal Weight);

/// <summary>Kilograms taken out of one recycled container, scanned onto a new ticket (section 19.48).</summary>
public sealed record ContainerDrawRequest(int ContainerId, decimal Weight);

public sealed record IssueTicketSummaryDto(
    int Id,
    int TicketNumber,
    int ShiftLineId,
    string ProductionLineName,
    string ShiftName,
    DateOnly ProductionDate,
    string Status,
    bool IsOpen,
    string IssuedByName,
    int LineCount,
    decimal TotalIssued,
    decimal TotalReturned,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt,
    // Packing (from Inventory Manager - P) rather than raw material (section 19.38).
    bool IsPacking = false);

public sealed record IssueTicketDto(
    int Id,
    int TicketNumber,
    int ShiftLineId,
    string ProductionLineName,
    string ShiftName,
    DateOnly ProductionDate,
    string Status,
    bool IsOpen,
    string IssuedByName,
    string? ClosedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt,
    string? Notes,
    IReadOnlyList<IssueTicketLineDto> Lines,
    // Why a ticket issued by mistake was cancelled (section 19.27).
    string? CancellationReason = null,
    // Packing (from Inventory Manager - P) rather than raw material (section 19.38).
    bool IsPacking = false,
    // Started and not yet issued (section 19.53), and what is typed on it so far.
    bool IsDraft = false,
    IReadOnlyList<IssueDraftLineDto>? DraftLines = null);

/// <summary>A material typed on a draft ticket, not yet issued (section 19.53).</summary>
public sealed record IssueDraftLineDto(
    int MaterialId,
    decimal Quantity,
    decimal? Count,
    decimal? Weight,
    // Recycled material's containers and the kilograms from each.
    IReadOnlyList<ContainerDrawRequest> Containers);

/// <summary>
/// Starts a ticket (section 19.53): its kind and its line only. It is given its number, and
/// nothing leaves the store until it is filled and issued.
/// </summary>
// MaterialIds: the materials the storekeeper is going to issue, picked as the ticket is
// started (section 19.59) — the store keeps far more than a shift ever takes, and a ticket
// listing all of them is mostly empty rows. Each starts on the draft with nothing typed.
public sealed record StartIssueTicketRequest(
    int ShiftLineId,
    bool IsPacking,
    string? Notes = null,
    IReadOnlyList<int>? MaterialIds = null);

/// <summary>
/// What is on a draft ticket — kept as typed, or issued. Saved, a material with nothing typed
/// yet stays on the draft, so the materials picked for it are still there tomorrow; issued,
/// only those with a figure go out.
/// </summary>
public sealed record SaveIssueDraftRequest(string? Notes, IReadOnlyList<IssueLineRequest> Lines);

/// <summary>Cancels a ticket issued by mistake, with why (section 19.27).</summary>
public sealed record CancelTicketRequest(string Reason);

/// <summary>
/// One material on a new ticket. Raw material: <c>Quantity</c>, weighed. Packing: its
/// <c>Count</c> and <c>Weight</c> (section 19.39) — the weight required for a material
/// issued by weight, the count for any other; where the required one is not given,
/// <c>Quantity</c> stands for it.
/// </summary>
public sealed record IssueLineRequest(
    int MaterialId,
    decimal Quantity,
    decimal? Count = null,
    decimal? Weight = null,
    // Recycled material: the containers it is taken from, and how much from each. Its
    // quantity is their total (section 19.48).
    IReadOnlyList<ContainerDrawRequest>? Containers = null);

/// <summary>
/// Issuing material. Every line leaves the store the moment the ticket is created —
/// that is what makes the stock figure true while the shift is still running.
/// </summary>
public sealed record CreateIssueTicketRequest(
    int ShiftLineId,
    string? Notes,
    IReadOnlyList<IssueLineRequest> Lines);

/// <summary>
/// What came back. Raw material weighed; packing by count and weight, by the same rule as
/// issuing it. A material not named here returned nothing.
/// </summary>
public sealed record ReturnLineRequest(
    int MaterialId,
    decimal Quantity,
    decimal? Count = null,
    decimal? Weight = null,
    // Recycled material comes back into a new container of its own, so its colour is
    // asked (section 19.48).
    int? ColorId = null);

/// <summary>
/// What came back. The tablet's time zone names a recycled leftover's container by the
/// factory's clock (section 19.48).
/// </summary>
public sealed record RecordReturnsRequest(IReadOnlyList<ReturnLineRequest> Lines, int UtcOffsetMinutes = 0);

/// <summary>
/// Who may handle a ticket: the kinds of material, and for an operator the line (section
/// 19.60). A storekeeper issues his kind to any line. An operator issues to his own line
/// only — the one he is set on for its shift — so <see cref="OperatorUserId"/> names him;
/// null for everyone else. A <see cref="MaterialScope"/> alone is a storekeeper's scope.
/// </summary>
public sealed record IssueScope(MaterialScope Kinds, int? OperatorUserId = null)
{
    public static readonly IssueScope All = new(MaterialScope.All);

    public static implicit operator IssueScope(MaterialScope kinds) => new(kinds);
}

/// <summary>
/// Material issue and return (specification section 7).
///
/// Declared here, implemented in Infrastructure.
/// </summary>
public interface IMaterialIssueService
{
    /// <summary>
    /// The tickets, newest first, a page at a time (section 19.41). <paramref name="scope"/>
    /// keeps to raw or packing tickets, so each storekeeper sees his own (section 19.38).
    /// </summary>
    Task<Page<IssueTicketSummaryDto>> GetAllAsync(
        int? shiftReportId = null,
        bool openOnly = false,
        IssueScope? scope = null,
        PageRequest? page = null,
        CancellationToken cancellationToken = default);

    Task<Result<IssueTicketDto>> GetAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Issues the material and takes it out of the store, both or neither.
    /// <paramref name="scope"/> is the kind the person may issue — raw for Inventory
    /// Manager - R, packing for Inventory Manager - P; the other kind is refused.
    /// </summary>
    Task<Result<IssueTicketDto>> CreateAsync(
        CreateIssueTicketRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default);

    /// <summary>Starts an empty draft ticket, with its number (section 19.53).</summary>
    Task<Result<IssueTicketDto>> StartAsync(
        StartIssueTicketRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default);

    /// <summary>Keeps what is typed on a draft, without touching the store.</summary>
    Task<Result<IssueTicketDto>> SaveDraftAsync(
        int id,
        SaveIssueDraftRequest request,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default);

    /// <summary>Issues a draft: every check of issuing, and the material leaves the store.</summary>
    Task<Result<IssueTicketDto>> IssueDraftAsync(
        int id,
        SaveIssueDraftRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a draft nobody needs. It took nothing, so nothing is put back.</summary>
    Task<Result<bool>> DeleteDraftAsync(
        int id,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default);

    /// <summary>Takes the leftover back in. May be done more than once as it comes back.</summary>
    Task<Result<IssueTicketDto>> RecordReturnsAsync(
        int id,
        RecordReturnsRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancels an open ticket issued by mistake (section 19.27). Everything on it that has not
    /// come back goes back to the store, so it used nothing.
    /// </summary>
    Task<Result<IssueTicketDto>> CancelAsync(
        int id,
        CancelTicketRequest request,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default);

    /// <summary>Closes the ticket. What is not returned by now counts as used.</summary>
    Task<Result<IssueTicketDto>> CloseAsync(
        int id,
        int userId,
        IssueScope? scope = null,
        CancellationToken cancellationToken = default);
}
