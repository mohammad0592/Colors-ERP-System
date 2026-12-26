using Colors.Domain.Entities.Shifts;
using Colors.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Colors.Infrastructure.Persistence.Configurations;

public class ShiftReportConfiguration : IEntityTypeConfiguration<ShiftReport>
{
    public void Configure(EntityTypeBuilder<ShiftReport> builder)
    {
        builder.ToTable("ShiftReports");

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Notes).HasMaxLength(1000);

        builder.Property(e => e.ElectricityStartMeter).HasPrecision(14, 2);
        builder.Property(e => e.ElectricityEndMeter).HasPrecision(14, 2);

        // Calculated on the entity, never stored — two values must not be able to
        // disagree with the third derived from them.
        builder.Ignore(e => e.ElectricityUsed);

        // One shift per day for the whole factory. Enforced here rather than only in
        // code, so two supervisors opening the same shift cannot both succeed and
        // split a day's production across two records.
        builder.HasIndex(e => new { e.ProductionDate, e.ShiftId })
            .IsUnique()
            .HasDatabaseName("ux_shift_reports_date_shift");

        // A second index, ux_shift_reports_single_open, allows only one Open row in the
        // whole table — the factory works one shift at a time (specification section 2).
        // It lives in the migration as SQL rather than here, because it indexes a
        // constant:
        //
        //     CREATE UNIQUE INDEX ... ON "ShiftReports" ((TRUE)) WHERE "Status" = 'Open'
        //
        // Every open row then collides with every other open row. EF cannot express an
        // index on an expression, and cannot see this one, so it will never try to drop
        // it either.

        builder.HasOne(e => e.Shift)
            .WithMany()
            .HasForeignKey(e => e.ShiftId)
            .OnDelete(DeleteBehavior.Restrict);

        foreach (var userFk in new[]
                 {
                     nameof(ShiftReport.OpenedByUserId),
                     nameof(ShiftReport.ClosedByUserId),
                     nameof(ShiftReport.SupervisorUserId),
                     nameof(ShiftReport.ElectricityStartRecordedByUserId),
                     nameof(ShiftReport.ElectricityEndRecordedByUserId),
                 })
        {
            builder.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(userFk)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}

public class ShiftLineConfiguration : IEntityTypeConfiguration<ShiftLine>
{
    public void Configure(EntityTypeBuilder<ShiftLine> builder)
    {
        // Done says when and by whom, both or neither (section 19.45).
        builder.ToTable("ShiftLines", t => t.HasCheckConstraint(
            "ck_shift_lines_done_together",
            "(\"DoneAt\" IS NULL) = (\"DoneByUserId\" IS NULL)"));

        builder.Property(e => e.DowntimeHours).HasPrecision(9, 2);
        builder.Property(e => e.CycleTimeSeconds).HasPrecision(9, 2);
        builder.Property(e => e.ExtruderPressure).HasPrecision(9, 2);
        builder.Property(e => e.ExtruderAverageHeat).HasPrecision(9, 2);
        builder.Property(e => e.ExtruderSpeed).HasPrecision(9, 2);
        builder.Property(e => e.ExtruderTensionSpeed).HasPrecision(9, 2);
        builder.Ignore(e => e.HasExtruderSettings);
        builder.Property(e => e.Notes).HasMaxLength(1000);

        // Calculated on the entity, never stored.
        builder.Ignore(e => e.ActualProductionHours);

        // A line appears once in a shift.
        builder.HasIndex(e => new { e.ShiftReportId, e.ProductionLineId })
            .IsUnique()
            .HasDatabaseName("ux_shift_lines_report_line");

        // The list is nearly always "this line, most recent first".
        builder.HasIndex(e => e.ProductionLineId)
            .HasDatabaseName("ix_shift_lines_line");

        // A line's record has no meaning without its shift.
        builder.HasOne(e => e.ShiftReport)
            .WithMany(r => r.Lines)
            .HasForeignKey(e => e.ShiftReportId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.ProductionLine)
            .WithMany()
            .HasForeignKey(e => e.ProductionLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.OperatorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ShiftWorkerConfiguration : IEntityTypeConfiguration<ShiftWorker>
{
    public void Configure(EntityTypeBuilder<ShiftWorker> builder)
    {
        // A system user or a staff member with no account — exactly one (section 19.19).
        builder.ToTable("ShiftWorkers", t => t.HasCheckConstraint(
            "ck_shift_workers_one_person",
            "(\"UserId\" IS NULL) <> (\"StaffMemberId\" IS NULL)"));

        // One row per person per line — the same worker cannot be listed twice on the
        // same line, though he may legitimately appear on two lines in one shift. The
        // empty column of the other kind of person does not count: nulls never clash.
        builder.HasIndex(e => new { e.ShiftLineId, e.UserId })
            .IsUnique()
            .HasDatabaseName("ux_shift_workers_line_user");

        builder.HasIndex(e => new { e.ShiftLineId, e.StaffMemberId })
            .IsUnique()
            .HasDatabaseName("ux_shift_workers_line_staff");

        builder.HasOne(e => e.StaffMember)
            .WithMany()
            .HasForeignKey(e => e.StaffMemberId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShiftLine>()
            .WithMany(l => l.Workers)
            .HasForeignKey(e => e.ShiftLineId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ShiftWorkerRoleConfiguration : IEntityTypeConfiguration<ShiftWorkerRole>
{
    public void Configure(EntityTypeBuilder<ShiftWorkerRole> builder)
    {
        builder.ToTable("ShiftWorkerRoles");

        // A job listed twice for the same man says nothing the first row did not.
        builder.HasIndex(e => new { e.ShiftWorkerId, e.RoleId })
            .IsUnique()
            .HasDatabaseName("ux_shift_worker_roles_worker_role");

        builder.HasOne<ShiftWorker>()
            .WithMany(w => w.Roles)
            .HasForeignKey(e => e.ShiftWorkerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationRole>()
            .WithMany()
            .HasForeignKey(e => e.RoleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class StaffMemberConfiguration : IEntityTypeConfiguration<StaffMember>
{
    public void Configure(EntityTypeBuilder<StaffMember> builder)
    {
        builder.ToTable("StaffMembers");

        builder.Property(e => e.FullName).HasMaxLength(100);
        builder.Property(e => e.EmployeeNumber).HasMaxLength(20);

        // A number names one person; most staff have none, and nulls never clash.
        builder.HasIndex(e => e.EmployeeNumber)
            .IsUnique()
            .HasDatabaseName("ux_staff_members_employee_number");

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ScheduledShiftConfiguration : IEntityTypeConfiguration<ScheduledShift>
{
    public void Configure(EntityTypeBuilder<ScheduledShift> builder)
    {
        builder.ToTable("ScheduledShifts");

        builder.Property(e => e.NotOpenedReason).HasMaxLength(500);

        // A shift is planned once a day. Two plans for the same shift would both try to
        // open it, and the second would find it already open.
        builder.HasIndex(e => new { e.ProductionDate, e.ShiftId })
            .IsUnique()
            .HasDatabaseName("ux_scheduled_shifts_date_shift");

        // A shift is opened from one plan at most.
        builder.HasIndex(e => e.ShiftReportId)
            .IsUnique()
            .HasDatabaseName("ux_scheduled_shifts_report");

        builder.HasOne(e => e.Shift)
            .WithMany()
            .HasForeignKey(e => e.ShiftId)
            .OnDelete(DeleteBehavior.Restrict);

        // Restrict, not set-null: a plan that quietly lost its shift would look unopened,
        // and the next check would open the shift a second time. Discarding a shift
        // unhooks its plan on purpose and says why.
        builder.HasOne(e => e.ShiftReport)
            .WithMany()
            .HasForeignKey(e => e.ShiftReportId)
            .OnDelete(DeleteBehavior.Restrict);

        foreach (var userFk in new[]
                 {
                     nameof(ScheduledShift.SupervisorUserId),
                     nameof(ScheduledShift.ScheduledByUserId),
                     nameof(ScheduledShift.ChangedByUserId),
                 })
        {
            builder.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(userFk)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}

public class ScheduledShiftLineConfiguration : IEntityTypeConfiguration<ScheduledShiftLine>
{
    public void Configure(EntityTypeBuilder<ScheduledShiftLine> builder)
    {
        builder.ToTable("ScheduledShiftLines");

        // A line is planned once in a shift, as it appears once in a shift.
        builder.HasIndex(e => new { e.ScheduledShiftId, e.ProductionLineId })
            .IsUnique()
            .HasDatabaseName("ux_scheduled_shift_lines_shift_line");

        builder.HasOne(e => e.ScheduledShift)
            .WithMany(s => s.Lines)
            .HasForeignKey(e => e.ScheduledShiftId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.ProductionLine)
            .WithMany()
            .HasForeignKey(e => e.ProductionLineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.OperatorUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
