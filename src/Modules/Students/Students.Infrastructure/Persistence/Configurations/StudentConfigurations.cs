using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Students.Domain.Lists;
using Students.Domain.Students;

namespace Students.Infrastructure.Persistence.Configurations;

internal sealed class NationalityConfiguration : IEntityTypeConfiguration<Nationality>
{
    public void Configure(EntityTypeBuilder<Nationality> b)
    {
        b.ToTable("nationalities");
        b.HasKey(n => n.Id);
        b.Property(n => n.Code).HasMaxLength(2);
        b.Property(n => n.NameAr).HasMaxLength(100);
        b.Property(n => n.NameEn).HasMaxLength(100);
        b.HasIndex(n => n.Code).IsUnique();
    }
}

internal sealed class EducationLevelConfiguration : IEntityTypeConfiguration<EducationLevel>
{
    public void Configure(EntityTypeBuilder<EducationLevel> b)
    {
        b.ToTable("education_levels");
        b.HasKey(n => n.Id);
        b.Property(n => n.Code).HasMaxLength(30);
        b.Property(n => n.NameAr).HasMaxLength(100);
        b.Property(n => n.NameEn).HasMaxLength(100);
        b.HasIndex(n => n.Code).IsUnique();
    }
}

internal sealed class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> b)
    {
        b.ToTable("students");
        b.HasKey(s => s.Id);
        b.Property(s => s.StudentNumber).HasMaxLength(30);
        b.ComplexProperty(s => s.NameAr, n =>
        {
            n.Property(x => x.First).HasMaxLength(FourPartName.PartMaxLength).HasColumnName("FirstNameAr");
            n.Property(x => x.Father).HasMaxLength(FourPartName.PartMaxLength).HasColumnName("FatherNameAr");
            n.Property(x => x.Grandfather).HasMaxLength(FourPartName.PartMaxLength).HasColumnName("GrandfatherNameAr");
            n.Property(x => x.Family).HasMaxLength(FourPartName.PartMaxLength).HasColumnName("FamilyNameAr");
        });
        b.ComplexProperty(s => s.NameEn, n =>
        {
            n.Property(x => x.First).HasMaxLength(FourPartName.PartMaxLength).HasColumnName("FirstNameEn");
            n.Property(x => x.Father).HasMaxLength(FourPartName.PartMaxLength).HasColumnName("FatherNameEn");
            n.Property(x => x.Grandfather).HasMaxLength(FourPartName.PartMaxLength).HasColumnName("GrandfatherNameEn");
            n.Property(x => x.Family).HasMaxLength(FourPartName.PartMaxLength).HasColumnName("FamilyNameEn");
        });
        b.Property(s => s.FullNameAr).HasMaxLength(210);
        b.Property(s => s.FullNameEn).HasMaxLength(210);
        b.Property(s => s.Gender).HasConversion<short>();
        b.Property(s => s.IdType).HasConversion<short>();
        b.Property(s => s.Status).HasConversion<short>();
        b.Property(s => s.IdNumber).HasMaxLength(Student.IdNumberMaxLength);
        b.ComplexProperty(s => s.Passport, p =>
        {
            p.Property(x => x.Number).HasMaxLength(Student.IdNumberMaxLength).HasColumnName("PassportNumber");
            p.Property(x => x.IssuePlace).HasMaxLength(Student.TextMaxLength).HasColumnName("PassportIssuePlace");
            p.Property(x => x.IssueDate).HasColumnName("PassportIssueDate");
            p.Property(x => x.ExpiryDate).HasColumnName("PassportExpiryDate");
        });
        b.Property(s => s.BirthCity).HasMaxLength(Student.TextMaxLength);
        b.Property(s => s.BirthRegion).HasMaxLength(Student.TextMaxLength);
        b.Property(s => s.PrimaryLanguage).HasMaxLength(20);
        b.Property(s => s.PrimaryLanguageOther).HasMaxLength(Student.TextMaxLength);
        b.Property(s => s.Race).HasMaxLength(Student.TextMaxLength);
        b.Property(s => s.PhotoKey).HasMaxLength(200);
        b.Property(s => s.Mobile).HasMaxLength(32);
        b.Property(s => s.HomePhone).HasMaxLength(32);
        b.Property(s => s.WorkPhone).HasMaxLength(32);
        b.Property(s => s.Email).HasMaxLength(256);
        b.Property(s => s.PoBox).HasMaxLength(30);
        b.ComplexProperty(s => s.Address, a => a.MapNationalAddress());
        b.Property(s => s.PriorSchooling).HasMaxLength(Student.TextMaxLength);
        b.ComplexProperty(s => s.Social, r =>
        {
            r.Property(x => x.LivesWith).HasMaxLength(Student.TextMaxLength).HasColumnName("LivesWith");
            r.Property(x => x.SiblingOrder).HasColumnName("SiblingOrder");
            r.Property(x => x.PreviousEnvironment).HasMaxLength(Student.TextMaxLength).HasColumnName("PreviousEnvironment");
            r.Property(x => x.CurrentEnvironment).HasMaxLength(Student.TextMaxLength).HasColumnName("CurrentEnvironment");
            r.Property(x => x.HasFriendsOfSameAge).HasColumnName("HasFriendsOfSameAge");
            r.Property(x => x.LeisureActivities).HasColumnName("LeisureActivities");
            r.Property(x => x.InterestsAndHobbies).HasMaxLength(Student.NoteMaxLength).HasColumnName("InterestsAndHobbies");
            r.Property(x => x.GuardianObservations).HasMaxLength(Student.NoteMaxLength).HasColumnName("GuardianObservations");
            r.Property(x => x.SocialWorkerObservations).HasMaxLength(Student.NoteMaxLength).HasColumnName("SocialWorkerObservations");
            r.Property(x => x.ResearcherName).HasMaxLength(Student.TextMaxLength).HasColumnName("SocialResearcherName");
            r.Property(x => x.ResearchDate).HasColumnName("SocialResearchDate");
        });
        b.ComplexProperty(s => s.Noor, n =>
        {
            n.Property(x => x.Username).HasMaxLength(Student.TextMaxLength).HasColumnName("NoorUsername");
            n.Property(x => x.EducationOffice).HasMaxLength(Student.TextMaxLength).HasColumnName("NoorEducationOffice");
            n.Property(x => x.StudySystem).HasMaxLength(Student.TextMaxLength).HasColumnName("NoorStudySystem");
            n.Property(x => x.FileStatus).HasMaxLength(Student.TextMaxLength).HasColumnName("NoorFileStatus");
            n.Property(x => x.RecordStatus).HasMaxLength(Student.TextMaxLength).HasColumnName("NoorRecordStatus");
        });
        b.Property(s => s.Notes).HasMaxLength(Student.NoteMaxLength);
        b.Property(s => s.Version).IsRowVersion();
        b.HasOne<Nationality>().WithMany().HasForeignKey(s => s.NationalityId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Nationality>().WithMany().HasForeignKey(s => s.BirthCountryId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(s => s.IdNumber).IsUnique();
        b.HasIndex(s => s.StudentNumber, "IX_students_StudentNumber").IsUnique();
        b.HasIndex(s => new { s.BranchId, s.Status });
        b.HasOne<Students.Domain.Families.Family>().WithMany().HasForeignKey(s => s.FamilyId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(s => s.FamilyId);
        b.HasIndex(s => s.FullNameAr).HasMethod("gin").HasOperators("gin_trgm_ops");

        // The search ORs these with the Arabic name: each needs its own trigram index, or none is used (review fix).
        b.HasIndex(s => s.FullNameEn).HasMethod("gin").HasOperators("gin_trgm_ops");
        b.HasIndex(s => s.StudentNumber, "IX_students_StudentNumber_trgm").HasMethod("gin").HasOperators("gin_trgm_ops");
    }
}

internal sealed class StudentSuspensionConfiguration : IEntityTypeConfiguration<StudentSuspension>
{
    public const string OneOpenIndex = "ix_student_suspensions_one_open";

    public void Configure(EntityTypeBuilder<StudentSuspension> b)
    {
        b.ToTable("student_suspensions");
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.Reason).HasMaxLength(StudentSuspension.ReasonMaxLength);
        b.HasOne<Student>().WithMany().HasForeignKey(s => s.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(s => s.StudentId);
        b.HasIndex(s => s.StudentId, OneOpenIndex).IsUnique().HasFilter("\"EndedAt\" IS NULL");
    }
}

internal sealed class StudentPreviousSchoolConfiguration : IEntityTypeConfiguration<StudentPreviousSchool>
{
    public void Configure(EntityTypeBuilder<StudentPreviousSchool> b)
    {
        b.ToTable("student_previous_schools");
        b.HasKey(p => p.Id);
        b.Property(p => p.SchoolName).HasMaxLength(StudentPreviousSchool.NameMaxLength);
        b.Property(p => p.Location).HasMaxLength(Student.TextMaxLength);
        b.Property(p => p.CurriculumType).HasMaxLength(Student.TextMaxLength);
        b.Property(p => p.LicenceNumber).HasMaxLength(50);
        b.Property(p => p.Year).HasMaxLength(30);
        b.Property(p => p.LastGrade).HasMaxLength(50);
        b.Property(p => p.Average).HasPrecision(5, 2);
        b.HasOne<Student>().WithMany().HasForeignKey(p => p.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(p => new { p.StudentId, p.Sequence });
    }
}
