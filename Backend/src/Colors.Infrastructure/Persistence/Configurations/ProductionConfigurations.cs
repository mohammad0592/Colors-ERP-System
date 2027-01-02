using Colors.Domain.Entities.Inventory;
using Colors.Domain.Entities.Production;
using Colors.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Colors.Infrastructure.Persistence.Configurations;

public class BatchConfiguration : IEntityTypeConfiguration<Batch>
{
    public void Configure(EntityTypeBuilder<Batch> builder)
    {
        builder.ToTable("Batches");

        builder.Property(e => e.Notes).HasMaxLength(500);

        // "What happened on batch 47?" must have one answer for ever.
        builder.HasIndex(e => e.BatchNumber)
            .IsUnique()
            .HasDatabaseName("ux_batches_number");

        builder.HasIndex(e => e.ShiftLineId).HasDatabaseName("ix_batches_shift_line");

        builder.HasOne(e => e.ShiftLine)
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class RollConfiguration : IEntityTypeConfiguration<Roll>
{
    public void Configure(EntityTypeBuilder<Roll> builder)
    {
        // The list's order, newest first, ends in the id, so a page is read by walking
        // this index from the cursor rather than sorting the whole table (section 19.41).
        builder.HasIndex(e => new { e.ProducedAt, e.Id }).HasDatabaseName("ix_rolls_paged");

        // A roll that has been measured weighs something and has a length. There is no
        // range beyond that (section 19.44); this is the outer wall no path gets past.
        builder.Property(e => e.GeneralCode).HasMaxLength(20);

        builder.ToTable("Rolls", t =>
        {
            t.HasCheckConstraint(
                "ck_rolls_measured_positive",
                "(\"Weight\" IS NULL OR \"Weight\" > 0) AND (\"Length\" IS NULL OR \"Length\" > 0)");
            // Cancelled or scrapped says when, by whom and why, all three or none (19.27).
            t.HasCheckConstraint("ck_rolls_removed_together", "(\"RemovedAt\" IS NULL) = (\"RemovedByUserId\" IS NULL) AND (\"RemovedAt\" IS NULL) = (\"RemovalReason\" IS NULL)");
        });

        // Room for the colour's name at the end: 04N2309260844-White.
        builder.Property(e => e.RollCode).IsRequired().HasMaxLength(50);
        builder.Property(e => e.Weight).HasPrecision(9, 3);
        builder.Property(e => e.Length).HasPrecision(9, 3);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Notes).HasMaxLength(500);

        // The code the factory reads off the roll and repeats on every bag label.
        builder.HasIndex(e => e.RollCode)
            .IsUnique()
            .HasDatabaseName("ux_rolls_code");

        // Not unique: the number starts again when a supervisor resets it. The code is
        // unique, and the counter hands each number out once between resets.

        // "What is in stock?" — the question the thermo asks all day.
        builder.HasIndex(e => e.Status).HasDatabaseName("ix_rolls_status");

        builder.HasOne(e => e.Batch)
            .WithMany(b => b.Rolls)
            .HasForeignKey(e => e.BatchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.RecipeVersion)
            .WithMany()
            .HasForeignKey(e => e.RecipeVersionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Product)
            .WithMany()
            .HasForeignKey(e => e.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Color)
            .WithMany()
            .HasForeignKey(e => e.ColorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.ProducedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.MeasuredByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ExtruderSetup)
            .WithMany()
            .HasForeignKey(e => e.ExtruderSetupId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class RollNumberCounterConfiguration : IEntityTypeConfiguration<RollNumberCounter>
{
    public void Configure(EntityTypeBuilder<RollNumberCounter> builder)
    {
        builder.ToTable("RollNumberCounters", t =>
            t.HasCheckConstraint("ck_roll_number_positive", "\"NextNumber\" > 0"));

        // Handed out by the database, never by the code, so it is not generated here.
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.LastResetByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class BagNumberCounterConfiguration : IEntityTypeConfiguration<BagNumberCounter>
{
    public void Configure(EntityTypeBuilder<BagNumberCounter> builder)
    {
        builder.ToTable("BagNumberCounters", t =>
            t.HasCheckConstraint("ck_bag_number_positive", "\"NextNumber\" > 0"));

        // The day is the key: one row per day, added by the first bag of it.
        builder.HasKey(e => e.Day);
    }
}

public class RollTestReportConfiguration : IEntityTypeConfiguration<RollTestReport>
{
    public void Configure(EntityTypeBuilder<RollTestReport> builder)
    {
        builder.ToTable("RollTestReports", t =>
        {
            // Readings arrive one at a time (section 19.15), so each may be missing — but a
            // reading that is there is a real one.
            t.HasCheckConstraint("ck_roll_tests_positive", "\"PlateWeight\" IS NULL OR \"PlateWeight\" > 0");
            // The dry weight comes first and the wet one ten minutes later, so the dry may
            // stand alone; the wet never does, and a soaked piece is never lighter.
            t.HasCheckConstraint(
                "ck_roll_tests_absorbency",
                "(\"AbsorbencyDryWeight\" IS NULL OR \"AbsorbencyDryWeight\" > 0) AND "
                + "(\"AbsorbencyWetWeight\" IS NULL OR \"AbsorbencyWetWeight\" >= \"AbsorbencyDryWeight\")");
        });

        builder.Property(e => e.PlateWeight).HasPrecision(9, 3);
        builder.Property(e => e.ThicknessRs).HasPrecision(9, 3);
        builder.Property(e => e.ThicknessRm).HasPrecision(9, 3);
        builder.Property(e => e.ThicknessLm).HasPrecision(9, 3);
        builder.Property(e => e.ThicknessLs).HasPrecision(9, 3);
        builder.Property(e => e.Notes).HasMaxLength(500);

        builder.Property(e => e.AbsorbencyDryWeight).HasPrecision(9, 3);
        builder.Property(e => e.AbsorbencyWetWeight).HasPrecision(9, 3);

        // The mean of the four readings, and the absorbency, worked out on the entity.
        builder.Ignore(e => e.AverageThickness);
        builder.Ignore(e => e.AbsorbencyPercentage);

        // One report per roll, filled in and corrected in place.
        builder.HasIndex(e => e.RollId)
            .IsUnique()
            .HasDatabaseName("ux_roll_tests_roll");

        // Nullable one-to-one: a roll exists before its measurements do, so a required
        // relationship would make it impossible to save the roll at all.
        builder.HasOne(e => e.Roll)
            .WithOne(r => r.TestReport)
            .HasForeignKey<RollTestReport>(e => e.RollId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.TestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ThermoProductionConfiguration : IEntityTypeConfiguration<ThermoProduction>
{
    public void Configure(EntityTypeBuilder<ThermoProduction> builder)
    {
        builder.ToTable("ThermoProductions", t =>
        {
            // A roll cannot come out before it went in.
            t.HasCheckConstraint(
                "ck_thermo_finished_after_started",
                "\"FinishedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\"");

            // Left unfinished means taken out: a run still in the machine has no reason
            // to have stopped (section 19.23).
            t.HasCheckConstraint(
                "ck_thermo_unfinished_is_out",
                "\"UnfinishedReason\" IS NULL OR \"FinishedAt\" IS NOT NULL");
        });

        builder.Property(e => e.Notes).HasMaxLength(500);
        builder.Property(e => e.UnfinishedReason).HasMaxLength(500);

        // The total time in the machine, and whether it left its roll unfinished, worked
        // out from the columns here.
        builder.Ignore(e => e.TotalTimeMinutes);
        builder.Ignore(e => e.LeftUnfinished);

        // A roll is never split, but it can be taken out unfinished and go in again
        // (section 19.23). So: only one run finishes a roll, and only one is in the
        // machine at a time. The runs left unfinished are as many as there were.
        // Named, because two indexes on the same column are otherwise taken for one.
        builder.HasIndex(e => e.RollId, "ux_thermo_productions_roll")
            .IsUnique()
            .HasFilter("\"UnfinishedReason\" IS NULL");

        builder.HasIndex(e => e.RollId, "ux_thermo_productions_roll_in_machine")
            .IsUnique()
            .HasFilter("\"FinishedAt\" IS NULL");

        builder.HasIndex(e => e.ShiftLineId).HasDatabaseName("ix_thermo_productions_shift_line");

        builder.HasOne(e => e.Roll)
            .WithMany()
            .HasForeignKey(e => e.RollId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ShiftLine)
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.OperatorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ThermoTestReportConfiguration : IEntityTypeConfiguration<ThermoTestReport>
{
    public void Configure(EntityTypeBuilder<ThermoTestReport> builder)
    {
        builder.ToTable("ThermoTestReports", t =>
            // The outer walls. The service refuses these with a sentence the operator
            // can act on; this is what no code path can get past.
            t.HasCheckConstraint(
                "ck_thermo_tests_positive",
                "\"BagCount\" > 0 AND \"PieceCount\" > 0 AND \"PieceWeight\" > 0 "
                + "AND \"BagWeight\" > 0 "
                + "AND \"AbsorbentPercentage\" >= 0 AND \"AbsorbentPercentage\" <= 100"));

        builder.Property(e => e.PieceWeight).HasPrecision(9, 3);
        builder.Property(e => e.BagWeight).HasPrecision(9, 3);
        builder.Property(e => e.AbsorbentPercentage).HasPrecision(5, 2);
        builder.Property(e => e.Notes).HasMaxLength(500);

        builder.HasIndex(e => e.ThermoProductionId)
            .IsUnique()
            .HasDatabaseName("ux_thermo_tests_production");

        // Nullable one-to-one for the same reason as the roll's: the run exists before
        // anyone has counted what came out of it.
        builder.HasOne(e => e.ThermoProduction)
            .WithOne(p => p.TestReport)
            .HasForeignKey<ThermoTestReport>(e => e.ThermoProductionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.Product)
            .WithMany()
            .HasForeignKey(e => e.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.TestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.CountClosedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ThermoBagAdditionConfiguration : IEntityTypeConfiguration<ThermoBagAddition>
{
    public void Configure(EntityTypeBuilder<ThermoBagAddition> builder)
    {
        // Never negative. Zero only closes a count that already has bags, which the
        // service decides; a negative entry would be a correction by the back door.
        builder.ToTable("ThermoBagAdditions", t => t.HasCheckConstraint(
            "ck_thermo_bag_additions_count",
            "\"BagCount\" >= 0"));

        // An entry is part of its count, and goes with it.
        builder.HasOne(e => e.ThermoTestReport)
            .WithMany(r => r.Additions)
            .HasForeignKey(e => e.ThermoTestReportId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.AddedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ProducedBagConfiguration : IEntityTypeConfiguration<ProducedBag>
{
    public void Configure(EntityTypeBuilder<ProducedBag> builder)
    {
        // The list's order, newest first, ends in the id, so a page is read by walking
        // this index from the cursor rather than sorting the whole table (section 19.41).
        builder.HasIndex(e => new { e.CreatedAt, e.Id }).HasDatabaseName("ix_produced_bags_paged");

        builder.ToTable("ProducedBags", t =>
        {
            t.HasCheckConstraint(
                "ck_produced_bags_positive",
                "\"Weight\" > 0 AND \"PieceCount\" > 0");
            // Defective or cancelled says when, by whom and why, all three or none (19.27).
            t.HasCheckConstraint("ck_produced_bags_removed_together", "(\"RemovedAt\" IS NULL) = (\"RemovedByUserId\" IS NULL) AND (\"RemovedAt\" IS NULL) = (\"RemovalReason\" IS NULL)");
        });

        builder.Property(e => e.Weight).HasPrecision(9, 3);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Notes).HasMaxLength(500);

        builder.HasIndex(e => e.ThermoProductionId)
            .HasDatabaseName("ix_produced_bags_production");

        // "Which bags can go on a pallet?" — asked every time one is built.
        builder.HasIndex(e => e.Status).HasDatabaseName("ix_produced_bags_status");

        builder.HasOne(e => e.ThermoProduction)
            .WithMany(p => p.Bags)
            .HasForeignKey(e => e.ThermoProductionId)
            .OnDelete(DeleteBehavior.Restrict);

        // The shift the bag was counted on (section 19.51); a shift's report reads by it.
        builder.HasOne<Colors.Domain.Entities.Shifts.ShiftLine>()
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.ShiftLineId).HasDatabaseName("ix_produced_bags_shift_line");

        builder.HasOne(e => e.Color)
            .WithMany()
            .HasForeignKey(e => e.ColorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Product)
            .WithMany()
            .HasForeignKey(e => e.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class RecycledContainerConfiguration : IEntityTypeConfiguration<RecycledContainer>
{
    public void Configure(EntityTypeBuilder<RecycledContainer> builder)
    {
        // The list's order, newest first, ends in the id, so a page is read by walking
        // this index from the cursor rather than sorting the whole table (section 19.41).
        builder.HasIndex(e => new { e.RecordedAt, e.Id }).HasDatabaseName("ix_recycled_containers_paged");

        builder.ToTable("RecycledContainers", t =>
        {
            // A container of nothing is not a container. If the recycler did not run,
            // nothing is written (specification section 11).
            t.HasCheckConstraint("ck_recycled_containers_weight_positive", "\"Weight\" > 0");

            // What is left in it is never below nothing and never more than went in, or was
            // counted into it at a stocktake: the last guard against two tablets issuing the same container at once
            // (section 19.48).
            t.HasCheckConstraint(
                "ck_recycled_containers_remaining",
                "\"RemainingWeight\" >= 0 AND \"RemainingWeight\" <= \"Weight\" + \"StocktakeChange\"");

            // Filled by the recycler, left over from a ticket, or found at a stocktake — one
            // of the three.
            t.HasCheckConstraint(
                "ck_recycled_containers_one_source",
                "num_nonnulls(\"ShiftLineId\", \"ReturnedFromTicketId\", \"CountedAtStocktakeId\") = 1");
        });

        builder.Property(e => e.Weight).HasPrecision(18, 3);
        builder.Property(e => e.RemainingWeight).HasPrecision(18, 3);
        builder.Property(e => e.StocktakeChange).HasPrecision(18, 3);
        builder.Property(e => e.Notes).HasMaxLength(500);
        builder.Ignore(e => e.Taken);

        // Several containers a shift now; the index stays for reading a shift's own.
        builder.HasIndex(e => e.ShiftLineId).HasDatabaseName("ix_recycled_containers_shift_line");

        // The store's recycled material by colour reads only the containers with some left.
        builder.HasIndex(e => e.ColorId)
            .HasFilter("\"RemainingWeight\" > 0")
            .HasDatabaseName("ix_recycled_containers_in_store");

        builder.HasOne(e => e.ShiftLine)
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ReturnedFromTicket)
            .WithMany()
            .HasForeignKey(e => e.ReturnedFromTicketId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.CountedAtStocktake)
            .WithMany()
            .HasForeignKey(e => e.CountedAtStocktakeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Material)
            .WithMany()
            .HasForeignKey(e => e.MaterialId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Color)
            .WithMany()
            .HasForeignKey(e => e.ColorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.EditedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class RecycledContainerDrawConfiguration : IEntityTypeConfiguration<RecycledContainerDraw>
{
    public void Configure(EntityTypeBuilder<RecycledContainerDraw> builder)
    {
        builder.ToTable("RecycledContainerDraws", t =>
        {
            t.HasCheckConstraint("ck_recycled_container_draws_weight_positive", "\"Weight\" > 0");

            // No more left in it than went out in it (section 19.82).
            t.HasCheckConstraint(
                "ck_recycled_container_draws_returned",
                "\"ReturnedWeight\" IS NULL OR (\"ReturnedWeight\" >= 0 AND \"ReturnedWeight\" <= \"Weight\")");
        });

        builder.Property(e => e.Weight).HasPrecision(18, 3);
        builder.Property(e => e.ReturnedWeight).HasPrecision(18, 3);

        // One container's leftover is one new label: two tablets weighing it in cannot make two.
        builder.HasIndex(e => e.LeftoverContainerId)
            .IsUnique()
            .HasDatabaseName("ux_recycled_container_draws_leftover");

        builder.HasOne(e => e.LeftoverContainer)
            .WithMany()
            .HasForeignKey(e => e.LeftoverContainerId)
            .OnDelete(DeleteBehavior.Restrict);

        // A container is scanned once a ticket: taking more from it is one figure, not two.
        builder.HasIndex(e => new { e.TicketLineId, e.ContainerId })
            .IsUnique()
            .HasDatabaseName("ux_recycled_container_draws_line_container");

        builder.HasIndex(e => e.ContainerId).HasDatabaseName("ix_recycled_container_draws_container");

        builder.HasOne(e => e.TicketLine)
            .WithMany(l => l.Draws)
            .HasForeignKey(e => e.TicketLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Container)
            .WithMany()
            .HasForeignKey(e => e.ContainerId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExtruderPresetConfiguration : IEntityTypeConfiguration<ExtruderPreset>
{
    public void Configure(EntityTypeBuilder<ExtruderPreset> builder)
    {
        builder.ToTable("ExtruderPresets", t =>
            t.HasCheckConstraint(
                "ck_extruder_preset_above_zero",
                "\"Pressure\" > 0 AND \"AverageHeat\" > 0 AND \"Speed\" > 0 AND \"TensionSpeed\" > 0"));

        builder.Property(e => e.Name).HasMaxLength(60).IsRequired();
        builder.Property(e => e.Pressure).HasPrecision(9, 2);
        builder.Property(e => e.AverageHeat).HasPrecision(9, 2);
        builder.Property(e => e.Speed).HasPrecision(9, 2);
        builder.Property(e => e.TensionSpeed).HasPrecision(9, 2);

        // Two of one name could not be told apart when choosing. A removed one gives its
        // name back.
        builder.HasIndex(e => new { e.RecipeFamilyId, e.Name })
            .IsUnique()
            .HasFilter("\"IsActive\"")
            .HasDatabaseName("ux_extruder_presets_recipe_name");

        builder.HasOne(e => e.RecipeFamily)
            .WithMany()
            .HasForeignKey(e => e.RecipeFamilyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExtruderSetupConfiguration : IEntityTypeConfiguration<ExtruderSetup>
{
    public void Configure(EntityTypeBuilder<ExtruderSetup> builder)
    {
        builder.ToTable("ExtruderSetups");

        builder.Property(e => e.Pressure).HasPrecision(9, 2);
        builder.Property(e => e.AverageHeat).HasPrecision(9, 2);
        builder.Property(e => e.Speed).HasPrecision(9, 2);
        builder.Property(e => e.TensionSpeed).HasPrecision(9, 2);

        // What is on the machine is the line's latest row, read by walking this backwards.
        builder.HasIndex(e => new { e.ShiftLineId, e.SetAt, e.Id })
            .HasDatabaseName("ix_extruder_setups_line");

        builder.HasOne(e => e.ShiftLine)
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.RecipeVersion)
            .WithMany()
            .HasForeignKey(e => e.RecipeVersionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Preset)
            .WithMany()
            .HasForeignKey(e => e.PresetId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.SetByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ThermoProductChangeConfiguration : IEntityTypeConfiguration<ThermoProductChange>
{
    public void Configure(EntityTypeBuilder<ThermoProductChange> builder)
    {
        builder.ToTable("ThermoProductChanges");

        // The product now is the line's latest row, read by walking this index backwards.
        builder.HasIndex(e => new { e.ShiftLineId, e.SetAt, e.Id })
            .HasDatabaseName("ix_thermo_product_changes_line");

        builder.HasOne(e => e.ShiftLine)
            .WithMany()
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Product)
            .WithMany()
            .HasForeignKey(e => e.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.SetByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ThermoRunCarryOverConfiguration : IEntityTypeConfiguration<ThermoRunCarryOver>
{
    public void Configure(EntityTypeBuilder<ThermoRunCarryOver> builder)
    {
        builder.ToTable("ThermoRunCarryOvers");

        // A shift's report reads the rolls it carried out and the ones it carried in.
        builder.HasIndex(e => e.FromShiftLineId).HasDatabaseName("ix_thermo_run_carry_overs_from");
        builder.HasIndex(e => e.ToShiftLineId).HasDatabaseName("ix_thermo_run_carry_overs_to");
        builder.HasIndex(e => e.ThermoProductionId).HasDatabaseName("ix_thermo_run_carry_overs_run");

        builder.HasOne(e => e.ThermoProduction)
            .WithMany()
            .HasForeignKey(e => e.ThermoProductionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Colors.Domain.Entities.Shifts.ShiftLine>()
            .WithMany()
            .HasForeignKey(e => e.FromShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Colors.Domain.Entities.Shifts.ShiftLine>()
            .WithMany()
            .HasForeignKey(e => e.ToShiftLineId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ContainerNumberCounterConfiguration : IEntityTypeConfiguration<ContainerNumberCounter>
{
    public void Configure(EntityTypeBuilder<ContainerNumberCounter> builder)
    {
        builder.ToTable("ContainerNumberCounters", t =>
            t.HasCheckConstraint("ck_container_number_positive", "\"NextNumber\" > 0"));

        // The day is the key: one row per day, added by the first container recorded in it.
        builder.HasKey(e => e.Day);
    }
}

public class QualitySampleConfiguration : IEntityTypeConfiguration<QualitySample>
{
    public void Configure(EntityTypeBuilder<QualitySample> builder)
    {
        builder.ToTable("QualitySamples", t =>
        {
            // A piece weighs something, and the range it was judged by is a real range
            // (section 19.46).
            t.HasCheckConstraint("ck_quality_samples_weight_positive", "\"PieceWeight\" > 0");
            t.HasCheckConstraint(
                "ck_quality_samples_range",
                "\"MinPieceWeight\" > 0 AND \"MaxPieceWeight\" >= \"MinPieceWeight\"");
        });

        builder.Property(e => e.PieceWeight).HasPrecision(9, 3);
        builder.Property(e => e.MinPieceWeight).HasPrecision(9, 3);
        builder.Property(e => e.MaxPieceWeight).HasPrecision(9, 3);
        builder.Property(e => e.Notes).HasMaxLength(500);

        // Stored as words, so the table reads the way the screen does.
        builder.Property(e => e.Cut).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Solid).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Colour).HasConversion<string>().HasMaxLength(20);

        // Numbered within the run: no two samples of a roll share a number.
        builder.HasIndex(e => new { e.ThermoProductionId, e.SampleNumber })
            .IsUnique()
            .HasDatabaseName("ux_quality_samples_run_number");

        builder.HasOne(e => e.ThermoProduction)
            .WithMany(p => p.QualitySamples)
            .HasForeignKey(e => e.ThermoProductionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.TakenByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
