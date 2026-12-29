using BuildingBlocks.Definitions;
using Iep.Domain.Rooms;
using Iep.Domain.Schedules;
using Iep.Domain.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

/// <summary>The branch and the people live in other schemas: referenced by id, checked in code.</summary>
internal sealed class ClassScheduleConfiguration : IEntityTypeConfiguration<ClassSchedule>
{
    public void Configure(EntityTypeBuilder<ClassSchedule> b)
    {
        b.ToTable("class_schedules", t => t.HasCheckConstraint(
            "ck_class_schedules_approved",
            "(\"Status\" = 'Approved') = (\"ApprovedAt\" IS NOT NULL) AND (\"ApprovedBy\" IS NULL) = (\"ApprovedAt\" IS NULL)"));
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.Version).IsRowVersion();

        // One for each week. The lock of the branch sees to it first, also when the school days changed since.
        b.HasIndex(s => new { s.BranchId, s.FirstDay }, "ux_class_schedules_week").IsUnique();
    }
}

internal sealed class SchedulePlaceConfiguration : IEntityTypeConfiguration<SchedulePlace>
{
    public void Configure(EntityTypeBuilder<SchedulePlace> b)
    {
        b.ToTable("class_schedule_places", t => t.HasCheckConstraint("ck_class_schedule_places_order", "\"DayOrder\" > 0"));

        // One for each session. A session that is removed takes it along, and a Room stays while a place names it.
        b.HasKey(p => p.SessionId);
        b.Property(p => p.SessionId).ValueGeneratedNever();
        b.Property(p => p.Priority).HasConversion<string>().HasMaxLength(20);
        b.Property(p => p.Version).IsRowVersion();
        b.Ignore(p => p.Plan);
        b.HasOne<Session>().WithOne().HasForeignKey<SchedulePlace>(p => p.SessionId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Room>().WithMany().HasForeignKey(p => p.RoomId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(p => new { p.BranchId, p.Day });
        b.HasIndex(p => p.GroupId).HasFilter("\"GroupId\" IS NOT NULL");
    }
}

internal sealed class ClassScheduleChangeConfiguration : IEntityTypeConfiguration<ClassScheduleChange>
{
    public void Configure(EntityTypeBuilder<ClassScheduleChange> b)
    {
        // Either about a session, with all that names it and with its priority before and after, or about the order of a day.
        b.ToTable("class_schedule_changes", t => t.HasCheckConstraint(
            "ck_class_schedule_changes_kind",
            "(\"Kind\" = 'OrderChanged') = (\"OrderedDay\" IS NOT NULL) "
            + "AND num_nonnulls(\"SessionId\", \"StudentId\", \"ServiceNameAr\", \"ServiceNameEn\", \"SessionNumber\", \"PriorityBefore\", \"PriorityAfter\") "
            + "= CASE WHEN \"Kind\" = 'OrderChanged' THEN 0 ELSE 7 END "
            + "AND (\"DayBefore\" IS NOT NULL OR \"RoomBefore\" IS NULL) AND (\"DayAfter\" IS NOT NULL OR \"RoomAfter\" IS NULL) "
            + "AND (\"Kind\" <> 'TeacherChanged' OR \"TeacherBeforeId\" IS NOT NULL) AND (\"Kind\" <> 'OrderChanged' OR \"TeacherBeforeId\" IS NULL)"));
        b.HasKey(c => c.Id);
        b.Property(c => c.Id).ValueGeneratedNever();
        b.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.ServiceNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(c => c.ServiceNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(c => c.RoomBefore).HasMaxLength(Room.NameMaxLength);
        b.Property(c => c.RoomAfter).HasMaxLength(Room.NameMaxLength);
        b.Property(c => c.PriorityBefore).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.PriorityAfter).HasConversion<string>().HasMaxLength(20);

        // The session is no foreign key: it can be removed later, and the log stays.
        b.HasOne<ClassSchedule>().WithMany().HasForeignKey(c => c.ClassScheduleId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(c => new { c.ClassScheduleId, c.ChangedAt });
        // How long an applicant's data is kept asks for it.
        b.HasIndex(c => c.StudentId);
    }
}
