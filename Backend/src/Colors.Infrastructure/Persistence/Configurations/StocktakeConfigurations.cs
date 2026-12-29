using Colors.Domain.Entities.Stocktaking;
using Colors.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Colors.Infrastructure.Persistence.Configurations;

public class StocktakeConfiguration : IEntityTypeConfiguration<Stocktake>
{
    public void Configure(EntityTypeBuilder<Stocktake> builder)
    {
        // One that counts nothing would hold the shifts back for no reason (section 19.76).
        builder.ToTable("Stocktakes", t => t.HasCheckConstraint(
            "ck_stocktakes_counts_something",
            "\"CountsRolls\" OR \"CountsBagsAndPallets\" OR \"CountsRecycle\""));

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(e => e.Number).IsUnique().HasDatabaseName("ux_stocktakes_number");

        // One count at a time (section 19.66). Two open at once would each write off what
        // the other had scanned.
        builder.HasIndex(e => e.Status)
            .IsUnique()
            .HasFilter($"\"Status\" = '{nameof(StocktakeStatus.Counting)}'")
            .HasDatabaseName("ux_stocktakes_one_counting");

        builder.HasMany(e => e.Scans)
            .WithOne(s => s.Stocktake)
            .HasForeignKey(s => s.StocktakeId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(e => e.Changes)
            .WithOne(c => c.Stocktake)
            .HasForeignKey(c => c.StocktakeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class StocktakeScanConfiguration : IEntityTypeConfiguration<StocktakeScan>
{
    public void Configure(EntityTypeBuilder<StocktakeScan> builder)
    {
        builder.ToTable("StocktakeScans");

        builder.Property(e => e.Value).IsRequired().HasMaxLength(60);
        builder.Property(e => e.ObjectType).HasConversion<string>().HasMaxLength(20);

        builder.Property(e => e.CountedWeight).HasPrecision(18, 3);

        // A label scanned twice is counted once.
        builder.HasIndex(e => new { e.StocktakeId, e.Value })
            .IsUnique()
            .HasDatabaseName("ux_stocktake_scans_value");
    }
}

public class StocktakeChangeConfiguration : IEntityTypeConfiguration<StocktakeChange>
{
    public void Configure(EntityTypeBuilder<StocktakeChange> builder)
    {
        builder.ToTable("StocktakeChanges");

        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.ObjectType).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Code).IsRequired().HasMaxLength(60);
        builder.Property(e => e.Description).IsRequired().HasMaxLength(200);
        builder.Property(e => e.Was).IsRequired().HasMaxLength(200);
        builder.Property(e => e.Now).IsRequired().HasMaxLength(200);
    }
}
