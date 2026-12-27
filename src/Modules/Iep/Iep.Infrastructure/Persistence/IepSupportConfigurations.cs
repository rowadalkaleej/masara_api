using BuildingBlocks.Definitions;
using Iep.Domain.Ieps;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

internal sealed class IepAccommodationConfiguration : IEntityTypeConfiguration<IepAccommodation>
{
    public void Configure(EntityTypeBuilder<IepAccommodation> b)
    {
        // One that nobody suggested is part of the IEP from the start.
        b.ToTable("iep_accommodations", t => t.HasCheckConstraint(
            "ck_iep_accommodations_added", "\"SuggestionId\" IS NOT NULL OR \"AddedAt\" IS NOT NULL"));
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).ValueGeneratedNever();
        b.Ignore(a => a.Entry);
        b.Property(a => a.AccommodationCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(a => a.AccommodationNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(a => a.AccommodationNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(a => a.Type).HasConversion<string>().HasMaxLength(30);
        b.Property(a => a.Note).HasMaxLength(IepAccommodation.NoteMaxLength);
        b.HasMany(a => a.Subjects).WithOne().HasForeignKey(s => s.IepAccommodationId);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(a => a.IepId);

        // A suggestion is for one accommodation.
        b.HasOne<IepSuggestion>().WithOne().HasForeignKey<IepAccommodation>(a => a.SuggestionId).OnDelete(DeleteBehavior.NoAction);

        // An IEP has an accommodation once, beside those that are only suggested.
        b.HasIndex(a => new { a.IepId, a.AccommodationId }, "ux_iep_accommodations_once").IsUnique().HasFilter("\"AddedAt\" IS NOT NULL");
        b.HasIndex(a => a.IepId);
        b.HasIndex(a => a.AccommodationId);
    }
}

internal sealed class IepAccommodationSubjectConfiguration : IEntityTypeConfiguration<IepAccommodationSubject>
{
    public void Configure(EntityTypeBuilder<IepAccommodationSubject> b)
    {
        b.ToTable("iep_accommodation_subjects");
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Ignore(s => s.Subject);
        b.Property(s => s.SubjectCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(s => s.SubjectNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.SubjectNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(s => s.IepId);
        b.HasIndex(s => new { s.IepAccommodationId, s.SubjectId }).IsUnique();
        b.HasIndex(s => s.SubjectId);
    }
}

internal sealed class IepSessionFormConfiguration : IEntityTypeConfiguration<IepSessionForm>
{
    public void Configure(EntityTypeBuilder<IepSessionForm> b)
    {
        b.ToTable("iep_session_forms");
        b.HasKey(f => f.Id);
        b.Property(f => f.Id).ValueGeneratedNever();
        b.Ignore(f => f.Entry);
        b.Property(f => f.SessionFormCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(f => f.SessionFormNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(f => f.SessionFormNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);

        // An IEP has a form once.
        b.HasIndex(f => new { f.IepId, f.SessionFormId }).IsUnique();
        b.HasIndex(f => f.SessionFormId);
    }
}

internal sealed class ClassTimetableConfiguration : IEntityTypeConfiguration<ClassTimetable>
{
    public void Configure(EntityTypeBuilder<ClassTimetable> b)
    {
        b.ToTable("iep_class_timetables");
        b.HasKey(t => t.Id);
        b.Property(t => t.Id).ValueGeneratedNever();
        b.Property(t => t.FileName).HasMaxLength(ClassTimetable.FileNameMaxLength);
        b.Property(t => t.ContentType).HasMaxLength(100);
        b.Property(t => t.StorageKey).HasMaxLength(300);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(t => t.IepId).OnDelete(DeleteBehavior.Restrict);

        // One at a time, beside those that were replaced.
        b.HasIndex(t => t.IepId, "ux_iep_class_timetables_one_current").IsUnique().HasFilter("\"ReplacedAt\" IS NULL");
        b.HasIndex(t => t.IepId);
    }
}

internal sealed class ClassTimetableOpeningConfiguration : IEntityTypeConfiguration<ClassTimetableOpening>
{
    public void Configure(EntityTypeBuilder<ClassTimetableOpening> b)
    {
        b.ToTable("iep_class_timetable_openings");
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.HasOne<ClassTimetable>().WithMany().HasForeignKey(o => o.ClassTimetableId).OnDelete(DeleteBehavior.Restrict);
    }
}
