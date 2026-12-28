using Iep.Domain.Erasure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

// Erased students (masara_docs, ADR 1). None of these has a foreign key to an IEP.

internal sealed class AnonymousIepConfiguration : IEntityTypeConfiguration<AnonymousIep>
{
    public void Configure(EntityTypeBuilder<AnonymousIep> b)
    {
        b.ToTable("anonymous_ieps");
        b.HasKey(i => i.Id);
        b.Property(i => i.Id).ValueGeneratedNever();
        b.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(i => i.AnonymousStudentId);
    }
}

internal sealed class AnonymousGoalConfiguration : IEntityTypeConfiguration<AnonymousGoal>
{
    public void Configure(EntityTypeBuilder<AnonymousGoal> b)
    {
        b.ToTable("anonymous_goals");
        b.HasKey(g => g.Id);
        b.Property(g => g.Id).ValueGeneratedNever();
        b.HasOne<AnonymousIep>().WithMany().HasForeignKey(g => g.AnonymousIepId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(g => g.DomainId);
        b.HasIndex(g => g.SubjectId);
    }
}

internal sealed class AnonymousObjectiveConfiguration : IEntityTypeConfiguration<AnonymousObjective>
{
    public void Configure(EntityTypeBuilder<AnonymousObjective> b)
    {
        b.ToTable("anonymous_objectives");
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.MeasurementType).HasConversion<string>().HasMaxLength(20);
        b.HasOne<AnonymousGoal>().WithMany().HasForeignKey(o => o.AnonymousGoalId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(o => o.CatalogObjectiveId);
    }
}

internal sealed class AnonymousSessionResultConfiguration : IEntityTypeConfiguration<AnonymousSessionResult>
{
    public void Configure(EntityTypeBuilder<AnonymousSessionResult> b)
    {
        b.ToTable("anonymous_session_results");
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.HelpGiven).HasConversion<string>().HasMaxLength(20);
        b.HasOne<AnonymousObjective>().WithMany().HasForeignKey(r => r.AnonymousObjectiveId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(r => r.ServiceId);
    }
}

internal sealed class KeptMedicalSupportConfiguration : IEntityTypeConfiguration<KeptMedicalSupport>
{
    public void Configure(EntityTypeBuilder<KeptMedicalSupport> b)
    {
        b.ToTable("kept_medical_support");
        b.HasKey(m => m.Id);
        b.Property(m => m.Id).ValueGeneratedNever();
        b.HasIndex(m => m.StudentId);
    }
}
