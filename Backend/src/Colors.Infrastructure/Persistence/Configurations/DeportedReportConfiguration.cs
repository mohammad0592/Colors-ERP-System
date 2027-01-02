using Colors.Domain.Entities.Shifts;
using Colors.Domain.Entities.Stocktaking;
using Colors.Domain.Entities.System;
using Colors.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Colors.Infrastructure.Persistence.Configurations;

public class DeportedReportConfiguration : IEntityTypeConfiguration<DeportedReport>
{
    public void Configure(EntityTypeBuilder<DeportedReport> builder)
    {
        // The monthly report is of a month, a stocktake's of a stocktake and the others of a
        // shift, never two of them or none: a mark that names nothing would be a report
        // nobody can find.
        builder.ToTable("DeportedReports", t => t.HasCheckConstraint(
            "ck_deported_reports_names_one_thing",
            "(\"Report\" = 'Monthly') = (\"Month\" IS NOT NULL) "
            + "AND (\"Report\" = 'Stocktake') = (\"StocktakeId\" IS NOT NULL) "
            + "AND (\"Report\" NOT IN ('Monthly', 'Stocktake')) = (\"ShiftReportId\" IS NOT NULL)"));

        builder.Property(e => e.Report).HasConversion<string>().HasMaxLength(20);

        // One answer to "is it deported?". Two people ticking the same report at once must
        // not leave two rows that can later disagree.
        builder.HasIndex(e => new { e.Report, e.ShiftReportId })
            .IsUnique()
            .HasDatabaseName("ux_deported_reports_shift");
        builder.HasIndex(e => new { e.Report, e.Month })
            .IsUnique()
            .HasDatabaseName("ux_deported_reports_month");
        builder.HasIndex(e => new { e.Report, e.StocktakeId })
            .IsUnique()
            .HasDatabaseName("ux_deported_reports_stocktake");

        builder.HasOne<Stocktake>()
            .WithMany()
            .HasForeignKey(e => e.StocktakeId)
            .OnDelete(DeleteBehavior.Restrict);

        // Only an empty shift opened by mistake is ever deleted, and its reports go with it.
        builder.HasOne<ShiftReport>()
            .WithMany()
            .HasForeignKey(e => e.ShiftReportId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.ChangedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
