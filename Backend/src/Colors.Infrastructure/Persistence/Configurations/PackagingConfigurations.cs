using Colors.Domain.Entities.Packaging;
using Colors.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Colors.Infrastructure.Persistence.Configurations;

public class PalletNumberCounterConfiguration : IEntityTypeConfiguration<PalletNumberCounter>
{
    public void Configure(EntityTypeBuilder<PalletNumberCounter> builder)
    {
        builder.ToTable("PalletNumberCounters", t =>
            t.HasCheckConstraint("ck_pallet_number_positive", "\"NextNumber\" > 0"));

        // The day is the key: one row per day, added by the first pallet finished in it.
        builder.HasKey(e => e.Day);
    }
}

public class WoodenPalletConfiguration : IEntityTypeConfiguration<WoodenPallet>
{
    public void Configure(EntityTypeBuilder<WoodenPallet> builder)
    {
        // The list's order, newest first, ends in the id, so a page is read by walking
        // this index from the cursor rather than sorting the whole table (section 19.41).
        builder.HasIndex(e => new { e.CreatedAt, e.Id }).HasDatabaseName("ix_wooden_pallets_paged");

        builder.ToTable("WoodenPallets", t =>
        {
            // A pallet cannot be shipped before it was finished — full, or closed not full
            // (section 19.21) — or finished before it was started.
            t.HasCheckConstraint(
                "ck_pallets_dates_in_order",
                "(\"CompletedAt\" IS NULL OR \"CompletedAt\" >= \"CreatedAt\") "
                + "AND (\"ClosedAt\" IS NULL OR \"ClosedAt\" >= \"CreatedAt\") "
                + "AND (\"ShippedAt\" IS NULL OR \"CompletedAt\" IS NOT NULL OR \"ClosedAt\" IS NOT NULL) "
                + "AND (\"ShippedAt\" IS NULL OR \"ShippedAt\" >= COALESCE(\"CompletedAt\", \"ClosedAt\"))");

            // Closing is a date and a person, both or neither. A pallet is full or closed,
            // never both, and one that was cancelled never held a bag to close.
            t.HasCheckConstraint(
                "ck_pallets_closed_together",
                "(\"ClosedAt\" IS NULL) = (\"ClosedByUserId\" IS NULL) "
                + "AND (\"ClosedAt\" IS NULL OR (\"CompletedAt\" IS NULL AND \"CancelledAt\" IS NULL))");

            // The two travel together: an empty pallet has neither, a pallet that has
            // taken its first bag has both. One without the other is a half-set pallet
            // that no code path should be able to write.
            t.HasCheckConstraint(
                "ck_pallets_colour_and_product_together",
                "(\"ColorId\" IS NULL) = (\"ProductId\" IS NULL)");

            // Cancelling is one act with a date, a person and a reason — all three or
            // none. And a cancelled pallet was never filled, so it cannot also be
            // finished or shipped.
            t.HasCheckConstraint(
                "ck_pallets_cancelled_together",
                "(\"CancelledAt\" IS NULL) = (\"CancelledByUserId\" IS NULL) "
                + "AND (\"CancelledAt\" IS NULL) = (\"CancellationReason\" IS NULL) "
                + "AND (\"CancelledAt\" IS NULL "
                + "OR (\"CompletedAt\" IS NULL AND \"ShippedAt\" IS NULL))");

            // Shipping is a date and a person, both or neither — the same shape as
            // cancelling, and for the same reason: a date with nobody against it is a
            // pallet that left the factory on its own.
            t.HasCheckConstraint(
                "ck_pallets_shipped_together",
                "(\"ShippedAt\" IS NULL) = (\"ShippedByUserId\" IS NULL)");

            // Undoing a shipping is who, when and why — all three or none. And the three
            // are cleared when the pallet ships again, so a pallet can never read as
            // shipped and un-shipped at once.
            t.HasCheckConstraint(
                "ck_pallets_shipping_reversal_complete",
                "(\"ShippingReversedAt\" IS NULL) = (\"ShippingReversedByUserId\" IS NULL) "
                + "AND (\"ShippingReversedAt\" IS NULL) = (\"ShippingReversalReason\" IS NULL) "
                + "AND (\"ShippingReversedAt\" IS NULL OR \"ShippedAt\" IS NULL)");

            // Written off at a stocktake (section 19.66): who, when and which count, all three
            // or none — and a pallet written off is not also shipped.
            t.HasCheckConstraint(
                "ck_pallets_written_off_together",
                "(\"WrittenOffAt\" IS NULL) = (\"WrittenOffByUserId\" IS NULL) "
                + "AND (\"WrittenOffAt\" IS NULL) = (\"WrittenOffReason\" IS NULL) "
                + "AND (\"WrittenOffAt\" IS NULL OR \"ShippedAt\" IS NULL)");
        });

        builder.Property(e => e.WrittenOffReason).HasMaxLength(300);

        builder.Property(e => e.Notes).HasMaxLength(500);

        // The status is worked out from the dates and the bags on it.
        builder.Ignore(e => e.Status);

        builder.HasIndex(e => e.PalletNumber)
            .IsUnique()
            .HasDatabaseName("ux_pallets_number");

        builder.HasIndex(e => e.ShiftLineId).HasDatabaseName("ix_pallets_shift_line");

        builder.HasOne(e => e.ShiftLine)
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Color)
            .WithMany()
            .HasForeignKey(e => e.ColorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Product)
            .WithMany()
            .HasForeignKey(e => e.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.CancelledByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(e => e.CancellationReason).HasMaxLength(500);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.ShippedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.ShippingReversedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.ClosedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(e => e.ShippingReversalReason).HasMaxLength(500);
    }
}

public class PackagingConsumptionConfiguration : IEntityTypeConfiguration<PackagingConsumption>
{
    public void Configure(EntityTypeBuilder<PackagingConsumption> builder)
    {
        builder.ToTable("PackagingConsumptions");

        builder.Property(e => e.Notes).HasMaxLength(500);

        // Recorded once, at the end of the shift. A second record for the same line
        // would double every figure and there would be no way to say which was meant.
        builder.HasIndex(e => e.ShiftLineId)
            .IsUnique()
            .HasDatabaseName("ux_packaging_shift_line");

        builder.HasOne(e => e.ShiftLine)
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class PackagingConsumptionLineConfiguration
    : IEntityTypeConfiguration<PackagingConsumptionLine>
{
    public void Configure(EntityTypeBuilder<PackagingConsumptionLine> builder)
    {
        builder.ToTable("PackagingConsumptionLines", t =>
            // Nothing was used a negative number of times, and a weight of zero is not
            // a weighing — it is a box nobody filled in.
            t.HasCheckConstraint(
                "ck_packaging_lines_positive",
                "\"Quantity\" >= 0 AND (\"Weight\" IS NULL OR \"Weight\" > 0)"));

        builder.Property(e => e.Quantity).HasPrecision(12, 3);
        builder.Property(e => e.Weight).HasPrecision(12, 3);

        // Worked out from the quantity and the material's unit weight.
        builder.Ignore(e => e.ExpectedWeight);

        // One line per material. Two lines for large bags would have to be added
        // together by every reader, and one of them would forget.
        builder.HasIndex(e => new { e.ConsumptionId, e.MaterialId })
            .IsUnique()
            .HasDatabaseName("ux_packaging_lines_material");

        builder.HasOne(e => e.Consumption)
            .WithMany(c => c.Lines)
            .HasForeignKey(e => e.ConsumptionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.Material)
            .WithMany()
            .HasForeignKey(e => e.MaterialId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class BagPalletAssignmentConfiguration : IEntityTypeConfiguration<BagPalletAssignment>
{
    public void Configure(EntityTypeBuilder<BagPalletAssignment> builder)
    {
        builder.ToTable("BagPalletAssignments", t =>
            // A reversal is who, when and why. Any one of them alone is not a
            // correction, it is a half-written one.
            t.HasCheckConstraint(
                "ck_bag_pallet_reversal_complete",
                "(\"ReversedAt\" IS NULL AND \"ReversedByUserId\" IS NULL "
                + "AND \"ReversalReason\" IS NULL) "
                + "OR (\"ReversedAt\" IS NOT NULL AND \"ReversedByUserId\" IS NOT NULL "
                + "AND \"ReversalReason\" IS NOT NULL)"));

        builder.Property(e => e.ReversalReason).HasMaxLength(300);

        builder.Ignore(e => e.IsActive);

        // The rule the database enforces, because application code cannot: two tablets
        // can scan the same bag in the same moment.
        //
        // Partial, and it has to be. Rows are never deleted, so a plain unique index
        // would mean a bag scanned onto the wrong pallet could never go onto the right
        // one — the second row would be refused for ever. Restricting it to assignments
        // that have not been reversed keeps everything that matters: one pallet at a
        // time, no double scan, and the mistake still in the history.
        builder.HasIndex(e => e.ProducedBagId)
            .IsUnique()
            .HasFilter("\"ReversedAt\" IS NULL")
            .HasDatabaseName("ux_bag_pallet_bag");

        builder.HasIndex(e => e.WoodenPalletId).HasDatabaseName("ix_bag_pallet_pallet");

        // The partial dispatch that took the bag out, if one did (section 19.47).
        builder.Ignore(e => e.IsOnPallet);
        builder.HasOne(e => e.PalletDispatch)
            .WithMany(d => d.Bags)
            .HasForeignKey(e => e.PalletDispatchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ProducedBag)
            .WithMany()
            .HasForeignKey(e => e.ProducedBagId)
            .OnDelete(DeleteBehavior.Restrict);

        // The shift the bag went on the pallet in (section 19.51).
        builder.HasOne<Colors.Domain.Entities.Shifts.ShiftLine>()
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.ShiftLineId).HasDatabaseName("ix_bag_pallet_assignments_shift_line");

        builder.HasOne(e => e.WoodenPallet)
            .WithMany(p => p.Assignments)
            .HasForeignKey(e => e.WoodenPalletId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.AssignedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.ReversedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class PalletDispatchConfiguration : IEntityTypeConfiguration<PalletDispatch>
{
    public void Configure(EntityTypeBuilder<PalletDispatch> builder)
    {
        builder.ToTable("PalletDispatches", t =>
        {
            // Something left, or it is not a dispatch.
            t.HasCheckConstraint("ck_pallet_dispatches_bags", "\"BagCount\" > 0");

            // Taken back is who, when and why, all three or none.
            t.HasCheckConstraint(
                "ck_pallet_dispatches_reversal_complete",
                "(\"ReversedAt\" IS NULL AND \"ReversedByUserId\" IS NULL AND \"ReversalReason\" IS NULL) "
                + "OR (\"ReversedAt\" IS NOT NULL AND \"ReversedByUserId\" IS NOT NULL "
                + "AND \"ReversalReason\" IS NOT NULL)");
        });

        builder.Property(e => e.Weight).HasPrecision(18, 3);
        builder.Property(e => e.ReversalReason).HasMaxLength(300);

        // Newest first is how they are read.
        builder.HasIndex(e => new { e.DispatchedAt, e.Id }).HasDatabaseName("ix_pallet_dispatches_when");

        builder.HasOne(e => e.WoodenPallet)
            .WithMany()
            .HasForeignKey(e => e.WoodenPalletId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.DispatchedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.ReversedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
