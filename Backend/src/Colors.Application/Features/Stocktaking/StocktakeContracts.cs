using Colors.Application.Common.Models;

namespace Colors.Application.Features.Stocktaking;

// Counting the warehouse's rolls, bags and pallets (specification section 19.66), and its
// containers of recycled material (section 19.75): the warehouse is scanned, the
// differences reviewed, then applied at once.

/// <summary>
/// What a new stocktake is to count (section 19.76). What is not chosen keeps its stock. Left
/// out of the request, a choice is made: a program written before there was one means all.
/// </summary>
public sealed record StartStocktakeRequest(bool Rolls = true, bool BagsAndPallets = true, bool Recycle = true);

/// <summary>A stocktake in the list.</summary>
public sealed record StocktakeSummaryDto(
    int Id,
    int Number,
    // "Counting", "Applied", "Cancelled"
    string Status,
    string OpenedByName,
    DateTimeOffset OpenedAt,
    string? AppliedByName,
    DateTimeOffset? AppliedAt,
    int ScanCount,
    bool CountsRolls = true,
    bool CountsBagsAndPallets = true,
    bool CountsRecycle = true);

/// <summary>One label scanned, as the counter sees it come up.</summary>
public sealed record StocktakeScanDto(
    int Id,
    string Value,
    // "Roll", "Bag", "Pallet", "Container"; null for a label the system does not know.
    string? Kind,
    // The roll code, or the label; and what it is.
    string Code,
    string Description,
    // A pallet being recounted, or the pallet a bag was recounted onto.
    bool IsRecount,
    string? RecountOfPallet,
    string ScannedByName,
    DateTimeOffset ScannedAt,
    // A container's: what the system says is in it, what it weighed if it was weighed, and
    // whether this stocktake gave it its label.
    decimal? SystemWeight = null,
    decimal? CountedWeight = null,
    bool IsNewContainer = false,
    // What it is, in parts, so the counted stock can be grouped and filtered (section 19.77):
    // the product, a roll's recipe or a container's material; its colour; and its status.
    string? Product = null,
    string? Colour = null,
    string? State = null);

/// <summary>A stocktake with its running counts and its latest scans.</summary>
public sealed record StocktakeDto(
    int Id,
    int Number,
    string Status,
    string OpenedByName,
    DateTimeOffset OpenedAt,
    string? AppliedByName,
    DateTimeOffset? AppliedAt,
    int RollsScanned,
    int BagsScanned,
    int PalletsScanned,
    int UnknownScanned,
    // The last scans, newest first, so the counter sees each one land.
    IReadOnlyList<StocktakeScanDto> RecentScans,
    // Pallets whose bags are being counted one by one, with how many so far.
    IReadOnlyList<StocktakeRecountDto> Recounts,
    // Once applied: what it changed.
    IReadOnlyList<StocktakeChangeDto> Changes,
    int ContainersScanned = 0,
    bool CountsRolls = true,
    bool CountsBagsAndPallets = true,
    bool CountsRecycle = true);

public sealed record StocktakeRecountDto(int PalletId, string PalletCode, int BagsScanned, int BagsRecorded);

/// <summary>What was scanned or typed. A bag with a pallet named is counted onto that pallet.</summary>
public sealed record StocktakeScanRequest(string Value, int? RecountPalletId = null);

/// <summary>What a scanned container weighed. Null takes the weight back: it was only scanned.</summary>
public sealed record StocktakeWeightRequest(decimal? Weight);

/// <summary>
/// Recycled material found in the store with no label on it (section 19.75): its colour and
/// weight. It is given a container's code, to be printed and stuck on.
/// </summary>
public sealed record StocktakeContainerRequest(int ColorId, decimal Weight, int UtcOffsetMinutes = 0);

/// <summary>
/// One difference the review found (section 19.66). <c>Key</c> names it when applying, to
/// leave it out. A line that cannot be applied — a cancelled roll that was scanned, an
/// unknown label — is shown for someone to look into, and changes nothing.
/// </summary>
public sealed record StocktakeReviewLineDto(
    string Key,
    // "Missing", "Found", "Moved", "Weighed", "Attention", "Unknown"
    string Group,
    string Kind,
    string Code,
    string Description,
    string Was,
    string Now,
    bool CanApply);

public sealed record StocktakeReviewDto(
    int StocktakeId,
    int Number,
    // What the system expected in the warehouse, and what was scanned.
    int RollsExpected,
    int BagsExpected,
    int PalletsExpected,
    int RollsScanned,
    int BagsScanned,
    int PalletsScanned,
    IReadOnlyList<StocktakeReviewLineDto> Lines,
    int ContainersExpected,
    int ContainersScanned,
    IReadOnlyList<StocktakeRecycledDto> Recycled);

/// <summary>
/// One recycled material: what Inventory says of it now, and what the containers counted
/// hold — which is what Inventory will say once every line of it is applied (section 19.75).
/// </summary>
public sealed record StocktakeRecycledDto(string Code, string Name, decimal InStock, decimal Counted);

/// <summary>Applies the review, less the lines left out by key.</summary>
public sealed record ApplyStocktakeRequest(IReadOnlyList<string>? Excluded);

/// <summary>One change an applied stocktake made.</summary>
public sealed record StocktakeChangeDto(
    string Group,
    string Kind,
    string Code,
    string Description,
    string Was,
    string Now);

public interface IStocktakeService
{
    Task<IReadOnlyList<StocktakeSummaryDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<Result<StocktakeDto>> GetAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Everything counted so far, or that a closed stocktake counted (section 19.77).
    /// </summary>
    Task<Result<IReadOnlyList<StocktakeScanDto>>> GetScansAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Opens a count of what is chosen. Only between shifts, and only one at a time.</summary>
    Task<Result<StocktakeDto>> StartAsync(
        StartStocktakeRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Counts one label. Changes nothing in stock.</summary>
    Task<Result<StocktakeScanDto>> ScanAsync(
        int id,
        StocktakeScanRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Writes down what a scanned container weighed. Changes nothing in stock.</summary>
    Task<Result<StocktakeScanDto>> SetWeightAsync(
        int id,
        int scanId,
        StocktakeWeightRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives recycled material found without a label a container and its code, counted. It
    /// joins the stock when the stocktake is applied, and is gone if it is cancelled.
    /// </summary>
    Task<Result<StocktakeScanDto>> AddContainerAsync(
        int id,
        StocktakeContainerRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Counts a pallet and starts counting its bags one by one.</summary>
    Task<Result<StocktakeRecountDto>> StartRecountAsync(
        int id,
        StocktakeScanRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Takes back a scan made by mistake.</summary>
    Task<Result<bool>> RemoveScanAsync(int id, int scanId, CancellationToken cancellationToken = default);

    /// <summary>The differences between the count and the system, worked out now.</summary>
    Task<Result<StocktakeReviewDto>> ReviewAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Applies the differences, all at once, and closes the count.</summary>
    Task<Result<StocktakeDto>> ApplyAsync(
        int id,
        ApplyStocktakeRequest request,
        int userId,
        CancellationToken cancellationToken = default);

    /// <summary>Gives up the count. Nothing changes.</summary>
    Task<Result<StocktakeDto>> CancelAsync(int id, int userId, CancellationToken cancellationToken = default);

    /// <summary>The review — or, once applied, its changes — as an Excel file.</summary>
    Task<Result<byte[]>> ExcelAsync(int id, CancellationToken cancellationToken = default);
}
