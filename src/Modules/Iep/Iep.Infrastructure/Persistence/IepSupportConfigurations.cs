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
        b.Ignore(a => a.LastNewsAt);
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

internal sealed class AccommodationLookConfiguration : IEntityTypeConfiguration<AccommodationLook>
{
    public void Configure(EntityTypeBuilder<AccommodationLook> b)
    {
        b.ToTable("accommodation_looks");
        b.HasKey(l => new { l.IepId, l.TeacherId });
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(l => l.IepId);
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

internal static class IepFileConfiguration
{
    /// <param name="oneCurrent">The name of the index that keeps an IEP to one current file of the kind.</param>
    public static void IsFileOfAnIep<TFile>(this EntityTypeBuilder<TFile> b, string table, string oneCurrent)
        where TFile : IepFile
    {
        b.IsFileOfAPart(table);

        // One at a time, beside those that were replaced.
        b.HasIndex(t => t.IepId, oneCurrent).IsUnique().HasFilter("\"ReplacedAt\" IS NULL");
    }

    /// <summary>The same for a part of which an IEP can have several. The part says how it keeps to one current file.</summary>
    public static void IsFileOfAPart<TFile>(this EntityTypeBuilder<TFile> b, string table)
        where TFile : IepFile
    {
        b.ToTable(table);
        b.HasKey(t => t.Id);
        b.Property(t => t.Id).ValueGeneratedNever();
        b.Property(t => t.FileName).HasMaxLength(IepFile.FileNameMaxLength);
        b.Property(t => t.ContentType).HasMaxLength(100);
        b.Property(t => t.StorageKey).HasMaxLength(300);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(t => t.IepId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(t => t.IepId);
    }

    /// <param name="fileColumn">The name of the column with the file.</param>
    public static void IsOpeningOf<TOpening, TFile>(this EntityTypeBuilder<TOpening> b, string table, string fileColumn)
        where TOpening : IepFileOpening
        where TFile : IepFile
    {
        b.ToTable(table);
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.Property(o => o.FileId).HasColumnName(fileColumn);
        b.HasOne<TFile>().WithMany().HasForeignKey(o => o.FileId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ClassTimetableConfiguration : IEntityTypeConfiguration<ClassTimetable>
{
    public void Configure(EntityTypeBuilder<ClassTimetable> b) => b.IsFileOfAnIep("iep_class_timetables", "ux_iep_class_timetables_one_current");
}

internal sealed class ClassTimetableOpeningConfiguration : IEntityTypeConfiguration<ClassTimetableOpening>
{
    public void Configure(EntityTypeBuilder<ClassTimetableOpening> b) =>
        b.IsOpeningOf<ClassTimetableOpening, ClassTimetable>("iep_class_timetable_openings", "ClassTimetableId");
}

internal sealed class IepTeamMeetingConfiguration : IEntityTypeConfiguration<IepTeamMeeting>
{
    public void Configure(EntityTypeBuilder<IepTeamMeeting> b)
    {
        b.ToTable("iep_team_meetings");
        b.HasKey(m => m.IepId);
        b.Property(m => m.IepId).ValueGeneratedNever();
        b.Property(m => m.Attendees).HasMaxLength(IepTeamMeeting.AttendeesMaxLength);
        b.HasOne<IndividualPlan>().WithOne().HasForeignKey<IepTeamMeeting>(m => m.IepId);
    }
}

internal sealed class MeetingCopyConfiguration : IEntityTypeConfiguration<MeetingCopy>
{
    public void Configure(EntityTypeBuilder<MeetingCopy> b) => b.IsFileOfAnIep("iep_meeting_copies", "ux_iep_meeting_copies_one_current");
}

internal sealed class MeetingCopyOpeningConfiguration : IEntityTypeConfiguration<MeetingCopyOpening>
{
    public void Configure(EntityTypeBuilder<MeetingCopyOpening> b) =>
        b.IsOpeningOf<MeetingCopyOpening, MeetingCopy>("iep_meeting_copy_openings", "MeetingCopyId");
}
