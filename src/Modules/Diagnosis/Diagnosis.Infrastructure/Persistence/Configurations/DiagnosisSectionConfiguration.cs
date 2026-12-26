using System.Text.Json;
using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using Diagnosis.Domain.EducationalDiagnoses;
using Diagnosis.Domain.Sections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Diagnosis.Infrastructure.Persistence.Configurations;

// The catalog entries live in another module: referenced by id, counted by DiagnosisUsageProvider.

internal sealed class DiagnosisSectionConfiguration : IEntityTypeConfiguration<DiagnosisSection>
{
    public void Configure(EntityTypeBuilder<DiagnosisSection> b)
    {
        b.ToTable("sections");
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.DisciplineCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(s => s.DisciplineNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.DisciplineNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.State).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.Observations).HasMaxLength(DiagnosisSection.TextMaxLength);
        b.Property(s => s.Strengths).HasMaxLength(DiagnosisSection.TextMaxLength);
        b.Property(s => s.Needs).HasMaxLength(DiagnosisSection.TextMaxLength);
        b.Property(s => s.Note).HasMaxLength(DiagnosisSection.NoteMaxLength);
        b.Property(s => s.ReturnReason).HasMaxLength(DiagnosisSection.ReasonMaxLength);
        b.Property(s => s.RatingMeanings).HasColumnType("jsonb").HasConversion(
            meanings => JsonSerializer.Serialize(meanings, JsonSerializerOptions.Web),
            json => JsonSerializer.Deserialize<SignedRatingMeaning[]>(json, JsonSerializerOptions.Web),
            new ValueComparer<IReadOnlyList<SignedRatingMeaning>?>(
                (x, other) => x == null ? other == null : other != null && x.SequenceEqual(other),
                meanings => meanings == null ? 0 : meanings.Aggregate(0, HashCode.Combine), meanings => meanings)).IsNotAudited();
        b.Property(s => s.Version).IsRowVersion();
        b.Ignore(s => s.CurrentItems);
        b.Ignore(s => s.CurrentTools);
        b.HasOne<EducationalDiagnosis>().WithMany().HasForeignKey(s => s.EducationalDiagnosisId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(s => s.Items).WithOne().HasForeignKey(i => i.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(s => s.Tools).WithOne().HasForeignKey(t => t.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(s => s.Checklists).WithOne().HasForeignKey(c => c.SectionId).OnDelete(DeleteBehavior.Restrict);

        // One section for each discipline.
        b.HasIndex(s => new { s.EducationalDiagnosisId, s.DisciplineId }).IsUnique();
        b.HasIndex(s => s.DisciplineId);
        b.HasIndex(s => s.AssigneeId);
    }
}

internal sealed class SectionSkillItemConfiguration : IEntityTypeConfiguration<SectionSkillItem>
{
    public void Configure(EntityTypeBuilder<SectionSkillItem> b)
    {
        b.ToTable("section_items");
        b.HasKey(i => i.Id);
        b.Property(i => i.Id).ValueGeneratedNever();
        b.Property(i => i.NameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(i => i.NameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(i => i.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(i => i.UnitAr).HasMaxLength(SectionSkillItem.UnitMaxLength);
        b.Property(i => i.UnitEn).HasMaxLength(SectionSkillItem.UnitMaxLength);
        b.Property(i => i.Direction).HasConversion<string>().HasMaxLength(20);
        b.Property(i => i.SkillAreaCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(i => i.SkillAreaNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(i => i.SkillAreaNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(i => i.YesNo).HasConversion<string>().HasMaxLength(20);
        b.Property(i => i.Note).HasMaxLength(DiagnosisSection.NoteMaxLength);
        b.Ignore(i => i.Place);
        b.HasMany(i => i.Places).WithOne().HasForeignKey(p => p.SectionItemId).OnDelete(DeleteBehavior.Restrict);
        b.Ignore(i => i.Proposal);
        b.HasMany(i => i.Proposals).WithOne().HasForeignKey(p => p.SectionItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(i => i.Decision).WithOne().HasForeignKey<ItemDecision>(d => d.SectionItemId).OnDelete(DeleteBehavior.Restrict);

        // On the section once at a time; a removed one stays beside it as history.
        b.HasIndex(i => new { i.SectionId, i.SkillItemId }).IsUnique().HasFilter("\"RemovedAt\" IS NULL").HasDatabaseName("IX_section_items_one_current");
        b.HasIndex(i => i.SkillItemId);
        b.HasIndex(i => i.SkillAreaId);
    }
}

internal sealed class SectionItemPlaceConfiguration : IEntityTypeConfiguration<SectionItemPlace>
{
    public void Configure(EntityTypeBuilder<SectionItemPlace> b)
    {
        b.ToTable("section_item_places");
        b.HasKey(p => new { p.SectionItemId, p.ChecklistId });
        b.Property(p => p.SectionItemId).ValueGeneratedNever();
        b.Property(p => p.ChecklistId).ValueGeneratedNever();
        b.Property(p => p.SectionAr).HasMaxLength(SectionSkillItem.ChecklistSectionMaxLength);
        b.Property(p => p.SectionEn).HasMaxLength(SectionSkillItem.ChecklistSectionMaxLength);
    }
}

internal sealed class ItemProposalConfiguration : IEntityTypeConfiguration<ItemProposal>
{
    public void Configure(EntityTypeBuilder<ItemProposal> b)
    {
        b.ToTable("item_proposals");
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.Property(p => p.Decision).HasConversion<string>().HasMaxLength(20);
        b.Property(p => p.Note).HasMaxLength(DiagnosisSection.NoteMaxLength);
        b.HasIndex(p => p.SectionItemId).IsUnique().HasFilter("\"ReplacedAt\" IS NULL").HasDatabaseName("IX_item_proposals_one_current");
    }
}

internal sealed class ItemDecisionConfiguration : IEntityTypeConfiguration<ItemDecision>
{
    public void Configure(EntityTypeBuilder<ItemDecision> b)
    {
        b.ToTable("item_decisions");
        b.HasKey(d => d.SectionItemId);
        b.Property(d => d.SectionItemId).ValueGeneratedNever();
        b.Property(d => d.Decision).HasConversion<string>().HasMaxLength(20);
        b.Property(d => d.Note).HasMaxLength(DiagnosisSection.NoteMaxLength);
    }
}

internal sealed class SectionChecklistConfiguration : IEntityTypeConfiguration<SectionChecklist>
{
    public void Configure(EntityTypeBuilder<SectionChecklist> b)
    {
        b.ToTable("section_checklists");
        b.HasKey(c => c.Id);
        b.Property(c => c.Id).ValueGeneratedNever();
        b.Property(c => c.NameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(c => c.NameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.HasIndex(c => new { c.SectionId, c.ChecklistId }).IsUnique();
        b.HasIndex(c => c.ChecklistId);
    }
}

internal sealed class ToolResultConfiguration : IEntityTypeConfiguration<ToolResult>
{
    public void Configure(EntityTypeBuilder<ToolResult> b)
    {
        b.ToTable("section_tool_results");
        b.HasKey(t => t.Id);
        b.Property(t => t.Id).ValueGeneratedNever();
        b.Ignore(t => t.Tool);
        b.Property(t => t.ToolCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(t => t.ToolNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(t => t.ToolNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(t => t.Scores).HasColumnType("jsonb").HasConversion(
            scores => JsonSerializer.Serialize(scores, JsonSerializerOptions.Web),
            json => JsonSerializer.Deserialize<ToolScore[]>(json, JsonSerializerOptions.Web)!,
            new ValueComparer<IReadOnlyList<ToolScore>>(
                (a, other) => a!.SequenceEqual(other!), scores => scores.Aggregate(0, HashCode.Combine), scores => scores.ToArray()));
        b.HasIndex(t => t.SectionId);
        b.HasIndex(t => t.ToolId);
    }
}

internal sealed class OutsideReportConfiguration : IEntityTypeConfiguration<OutsideReport>
{
    public void Configure(EntityTypeBuilder<OutsideReport> b)
    {
        b.ToTable("outside_reports");
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.CentreName).HasMaxLength(OutsideReport.CentreNameMaxLength);
        b.Property(r => r.FileName).HasMaxLength(OutsideReport.FileNameMaxLength);
        b.Property(r => r.ContentType).HasMaxLength(100);
        b.Property(r => r.StorageKey).HasMaxLength(300);
        b.HasOne<DiagnosisSection>().WithMany().HasForeignKey(r => r.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(r => r.SectionId).IsUnique().HasFilter("\"ReplacedAt\" IS NULL").HasDatabaseName("IX_outside_reports_one_current");
    }
}

internal sealed class OutsideReportOpeningConfiguration : IEntityTypeConfiguration<OutsideReportOpening>
{
    public void Configure(EntityTypeBuilder<OutsideReportOpening> b)
    {
        b.ToTable("outside_report_openings");
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.HasOne<OutsideReport>().WithMany().HasForeignKey(o => o.OutsideReportId).OnDelete(DeleteBehavior.Restrict);
    }
}
