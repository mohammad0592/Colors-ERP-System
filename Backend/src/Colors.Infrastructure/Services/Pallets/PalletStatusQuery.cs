using Colors.Domain.Entities.Packaging;
using Colors.Domain.Enums;

namespace Colors.Infrastructure.Services.Pallets;

/// <summary>
/// A pallet's status as SQL (specification sections 10 and 19.41).
///
/// The status is never stored: <see cref="WoodenPallet.Status"/> reads it off the pallet's
/// dates and the bags on it. A list filtered on the server has to ask the same question
/// of the database, so it is asked here, in the same order — cancelled, shipped, partly
/// dispatched, full, closed, then whether any bag is on it — and every list that filters
/// by status uses this, so the filter and the badge on each row can never disagree.
/// </summary>
internal static class PalletStatusQuery
{
    /// <summary>Being built: not finished in any way, whether or not a bag is on it yet.</summary>
    public static IQueryable<WoodenPallet> BeingBuilt(this IQueryable<WoodenPallet> pallets) =>
        pallets.Where(p => p.CompletedAt == null && p.ClosedAt == null
                           && p.ShippedAt == null && p.CancelledAt == null && p.WrittenOffAt == null);

    public static IQueryable<WoodenPallet> WithStatus(
        this IQueryable<WoodenPallet> pallets,
        PalletStatus status) =>
        status switch
        {
            PalletStatus.Cancelled => pallets.Where(p => p.CancelledAt != null),
            // Next after cancelled, as in the status itself (section 19.66).
            PalletStatus.WrittenOff => pallets.Where(p => p.CancelledAt == null && p.WrittenOffAt != null),
            _ => pallets.Where(p => p.WrittenOffAt == null).WithLiveStatus(status),
        };

    /// <summary>The statuses of a pallet not written off, in the status's own order.</summary>
    private static IQueryable<WoodenPallet> WithLiveStatus(
        this IQueryable<WoodenPallet> pallets,
        PalletStatus status) =>
        status switch
        {
            PalletStatus.Shipped => pallets.Where(p => p.CancelledAt == null && p.ShippedAt != null),
            PalletStatus.PartlyDispatched => pallets.Where(p => p.CancelledAt == null && p.ShippedAt == null
                                                                && p.Assignments.Any(a => a.ReversedAt == null
                                                                                          && a.PalletDispatchId != null)),
            PalletStatus.Completed => pallets.Where(p => p.CancelledAt == null && p.ShippedAt == null
                                                         && p.CompletedAt != null
                                                         && !p.Assignments.Any(a => a.ReversedAt == null
                                                                                    && a.PalletDispatchId != null)),
            PalletStatus.ClosedNotFull => pallets.Where(p => p.CancelledAt == null && p.ShippedAt == null
                                                             && p.CompletedAt == null && p.ClosedAt != null
                                                             && !p.Assignments.Any(a => a.ReversedAt == null
                                                                                        && a.PalletDispatchId != null)),
            PalletStatus.Opened => pallets.BeingBuilt().Where(p => p.Assignments.Any(a => a.ReversedAt == null)),
            PalletStatus.Empty => pallets.BeingBuilt().Where(p => !p.Assignments.Any(a => a.ReversedAt == null)),
            _ => pallets.Where(p => false),
        };
}
