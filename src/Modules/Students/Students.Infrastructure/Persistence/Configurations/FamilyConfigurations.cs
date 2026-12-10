using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Students.Domain.Families;
using Students.Domain.Students;

namespace Students.Infrastructure.Persistence.Configurations;

/// <summary>Users live in Identity: <c>UserId</c> is referenced by id and checked in code.</summary>
internal sealed class StudentGuardianConfiguration : IEntityTypeConfiguration<StudentGuardian>
{
    public void Configure(EntityTypeBuilder<StudentGuardian> b)
    {
        b.ToTable("student_guardians");
        b.HasKey(g => g.Id);
        b.Property(g => g.Relation).HasConversion<short>();
        b.Property(g => g.RelationOther).HasMaxLength(StudentGuardian.RelationOtherMaxLength);
        b.Property(g => g.Version).IsRowVersion();
        b.HasOne<Student>().WithMany().HasForeignKey(g => g.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(g => new { g.StudentId, g.UserId }).IsUnique();
        b.HasIndex(g => g.StudentId, "ux_student_guardians_primary").IsUnique().HasFilter("\"IsPrimary\"");
        b.HasIndex(g => g.UserId);
    }
}

internal sealed class FamilyConfiguration : IEntityTypeConfiguration<Family>
{
    public void Configure(EntityTypeBuilder<Family> b)
    {
        b.ToTable("families");
        b.HasKey(f => f.Id);
        b.Property(f => f.FamilyCardNumber).HasMaxLength(Family.CardNumberMaxLength);
        b.ComplexProperty(f => f.Address, a => a.MapNationalAddress());
        b.Property(f => f.HousingType).HasMaxLength(Family.TextMaxLength);
        b.Property(f => f.IncomeLevel).HasMaxLength(Family.TextMaxLength);
        b.Property(f => f.ParentsRelationText).HasMaxLength(Family.TextMaxLength);
        b.Property(f => f.Version).IsRowVersion();
        b.HasIndex(f => f.FamilyCardNumber).IsUnique().HasFilter("\"FamilyCardNumber\" IS NOT NULL");
        b.HasIndex(f => f.HeadUserId);
    }
}

internal sealed class StudentRelativeConfiguration : IEntityTypeConfiguration<StudentRelative>
{
    public void Configure(EntityTypeBuilder<StudentRelative> b)
    {
        b.ToTable("student_relatives", t => t.HasCheckConstraint("ck_student_relatives_order", "\"StudentId\" < \"RelativeStudentId\""));
        b.HasKey(r => new { r.StudentId, r.RelativeStudentId });
        b.HasOne<Student>().WithMany().HasForeignKey(r => r.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Student>().WithMany().HasForeignKey(r => r.RelativeStudentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(r => r.RelativeStudentId);
    }
}
