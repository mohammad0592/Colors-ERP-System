using Colors.Application.Common.Models;

namespace Colors.Application.Features.Inventory;

/// <summary>
/// Everything the factory has made, in one list. Specification sections 8 to 10.
///
/// Rolls, bags and pallets are three different things, but the storekeeper asking
/// "where is this?" does not care which — he has a label in his hand. So they are
/// answered together, in one shape, and the barcode is the thing they share.
/// </summary>
public sealed record ProducedStockItemDto(
    // Roll · Bag · Pallet.
    string Kind,
    int Id,
    string Barcode,
    // What a person reads: the roll code, the product code, or the pallet number.
    string Code,
    string Description,
    string Status,
    // Whether it is still usable, whichever kind it is.
    bool IsAvailable,
    // Where it is now — its batch, the pallet it sits on, the line that built it.
    string Whereabouts,
    decimal? Weight,
    // A roll only. Bags and pallets are counted, not measured by length.
    decimal? Length,
    int? PieceCount,
    DateOnly ProductionDate,
    DateTimeOffset CreatedAt,
    // A roll only: the factory's general code for its kind (section 19.55). Null for a
    // kind with no code.
    string? GeneralCode = null);

/// <summary>
/// What the list of rolls, bags and pallets is narrowed to (section 19.78). Everything left
/// out is not filtered on.
/// </summary>
public sealed record ProducedStockFilter(
    // Roll, Bag or Pallet; null means all three.
    string? Kind = null,
    string? Status = null,
    // Matches a barcode, a roll code, a colour or a product.
    string? Search = null,
    // Ready to be used: a roll for the thermo, a bag for a pallet, a pallet for more bags.
    bool AvailableOnly = false,
    // In the warehouse, ready or not: what a stocktake would expect to find.
    bool InStoreOnly = false,
    // The recipe of a roll, the product of a bag or a pallet.
    int? TypeId = null,
    int? ColorId = null,
    int? ShiftId = null,
    // The production day, both ends included.
    DateOnly? From = null,
    DateOnly? To = null,
    // One of StockAge's keys.
    string? Age = null,
    bool OldestFirst = false);

/// <summary>
/// How long ago something was made, in the steps stock is usually looked at by
/// (section 19.78). Kept here once, so the group a person presses and the list it opens can
/// never disagree about where 30 days ends.
/// </summary>
public static class StockAge
{
    /// <summary>One step, in days since the production day; the last has no end.</summary>
    public sealed record Step(string Key, int FromDays, int? ToDays);

    public static readonly IReadOnlyList<Step> Steps =
    [
        new("0-30", 0, 30),
        new("31-60", 31, 60),
        new("61-90", 61, 90),
        new("91-180", 91, 180),
        new("181+", 181, null),
    ];

    public static Step? Find(string? key) => Steps.FirstOrDefault(s => s.Key == key?.Trim());
}

/// <summary>What the totals of the produced stock are split by.</summary>
public enum ProducedGrouping
{
    Type,
    Colour,
    Shift,
    Status,
    Month,
    Year,
    Age,
}

/// <summary>
/// One group. <c>Key</c> is what the list is filtered on to show it: an id, a status,
/// "2026-12", "2026", or an age. Both are empty for pallets with nothing on them, which have
/// no product or colour yet.
/// </summary>
public sealed record ProducedGroupDto(string Key, string Name, ProducedTotalsDto Totals);

/// <summary>
/// Rolls have a weight and a length, bags a weight and pieces, and a pallet what stands on it
/// now. A roll not weighed yet is counted in <c>Unweighed</c>, or its missing weight would
/// look like a light roll.
/// </summary>
public sealed record ProducedTotalsDto(
    int Count,
    decimal Weight,
    decimal Length,
    long Pieces,
    int Bags,
    int Unweighed);

public sealed record ProducedSummaryDto(ProducedTotalsDto Totals, IReadOnlyList<ProducedGroupDto> Groups);

/// <summary>One thing to pick in a filter.</summary>
public sealed record FilterChoiceDto(int Id, string Name);

public sealed record ProducedChoicesDto(
    IReadOnlyList<string> Statuses,
    IReadOnlyList<FilterChoiceDto> Types,
    IReadOnlyList<FilterChoiceDto> Colours,
    IReadOnlyList<FilterChoiceDto> Shifts,
    // The year the first was made, so the screen offers no year before it.
    int? FirstYear);

/// <summary>Everything printed on one label (specification section 12).</summary>
public sealed record BarcodeLabelDto(
    string Barcode,
    string Kind,
    // The line a man reads and can type when the label is torn.
    string HeadlineCode,
    // The roll a bag came from. The factory already prints this today.
    string? RollCode,
    // AB500B — the kind of bag, not the bag. Text only, never the barcode.
    string? ProductCode,
    string? ProductName,
    string? ColorName,
    int? PieceCount,
    decimal? Weight,
    decimal? Length,
    string? ShiftName,
    DateOnly ProductionDate,
    DateTimeOffset CreatedAt,
    // A roll only: the thickness its product asks for, printed so the man holding it can
    // see what it was meant to be (specification section 19.1). Null on bags and pallets,
    // and wherever the range has not been set.
    decimal? MinThickness,
    decimal? MaxThickness,
    // A roll only: its recipe, "3 — Absorbent" — the roll's type, printed where a bag
    // prints its product (specification section 19.17).
    string? RecipeName = null,
    // A bag only: the product's name in Arabic, under the English one (section 19.33).
    string? ProductArabicName = null);

/// <summary>
/// Produced stock and the labels that go on it.
///
/// Declared here, implemented in Infrastructure.
/// </summary>
public interface IProducedStockService
{
    /// <summary>
    /// Newest first unless asked otherwise, a page at a time, searched and filtered over
    /// every row (section 19.41).
    /// </summary>
    Task<Page<ProducedStockItemDto>> GetAsync(
        ProducedStockFilter filter,
        PageRequest? page = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// How much of one kind matches the filter, altogether and group by group
    /// (section 19.78). The same filter as the list, so the two always agree.
    /// </summary>
    Task<ProducedSummaryDto> GetSummaryAsync(
        ProducedStockFilter filter,
        ProducedGrouping groupBy,
        CancellationToken cancellationToken = default);

    /// <summary>What one kind can be filtered by: only what some of it actually is.</summary>
    Task<ProducedChoicesDto> GetChoicesAsync(string kind, CancellationToken cancellationToken = default);

    /// <summary>Every status the kind can be in, as the list shows them, for its filter.</summary>
    IReadOnlyList<string> GetStatuses(string? kind = null);

    /// <summary>What goes on the label for one barcode.</summary>
    Task<Result<BarcodeLabelDto>> GetLabelAsync(
        string barcode,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The labels for a whole run at once — one thermo form makes a dozen or more bags,
    /// and they are printed together as one job.
    ///
    /// Returned in the order asked for, so the labels come off the printer in the order
    /// the bags were made. A barcode that resolves to nothing is skipped rather than
    /// failing the sheet: one bad code must not stop the other thirteen printing.
    /// </summary>
    Task<IReadOnlyList<BarcodeLabelDto>> GetLabelsAsync(
        IReadOnlyList<string> barcodes,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Asked for as a body rather than a query string: a run can make a couple of hundred
/// bags, and that many codes in a URL is a length limit waiting to be hit.
/// </summary>
public sealed record LabelSheetRequest(IReadOnlyList<string> Barcodes);
