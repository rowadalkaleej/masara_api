using BuildingBlocks.Auditing;
using BuildingBlocks.Definitions;
using Iep.Domain.Ieps;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

/// <summary>The student and the diagnosis live in other schemas: referenced by id, checked in code. The ids of catalog entries
/// are counted by <see cref="IepUsageProvider"/>.</summary>
internal sealed class IndividualPlanConfiguration : IEntityTypeConfiguration<IndividualPlan>
{
    private const int CatalogValueMaxLength = 30;

    public void Configure(EntityTypeBuilder<IndividualPlan> b)
    {
        b.ToTable("ieps", t =>
        {
            t.HasCheckConstraint(
                "ck_ieps_partial_inclusion",
                "\"PlacementKind\" IS NOT DISTINCT FROM 'PartialInclusion' OR (\"PlacementPeriodsPerWeek\" IS NULL AND \"PlacementSharedActivities\" IS NULL)");
            t.HasCheckConstraint("ck_ieps_dates", "(\"StartDate\" IS NULL) = (\"EndDate\" IS NULL) AND \"EndDate\" >= \"StartDate\"");

            // The activation sets the dates, and what the guardians see.
            t.HasCheckConstraint("ck_ieps_active_dates", "\"Status\" <> 'Active' OR \"StartDate\" IS NOT NULL");
            t.HasCheckConstraint("ck_ieps_draft", "\"Status\" <> 'Draft' OR (\"StartDate\" IS NULL AND \"GuardianView\" IS NULL)");

            // Only a cancelled one has a reason, and only one that ended by itself has nobody who ended it.
            t.HasCheckConstraint(
                "ck_ieps_ended",
                "(\"Status\" IN ('Completed', 'Cancelled')) = (\"EndedAt\" IS NOT NULL) AND (\"EndedHow\" IS NULL) = (\"EndedAt\" IS NULL) "
                + "AND (\"Status\" = 'Cancelled') = (\"EndedHow\" IS NOT DISTINCT FROM 'Cancelled') AND (\"Status\" = 'Cancelled') = (\"CancelReason\" IS NOT NULL) "
                + "AND (\"EndedBy\" IS NULL) = (\"EndedHow\" IS NULL OR \"EndedHow\" = 'ByItself')");

            // One that was cancelled as a Draft never had anything confirmed to show.
            t.HasCheckConstraint(
                "ck_ieps_cancelled_shown", "NOT \"IsCancelledShown\" OR (\"Status\" = 'Cancelled' AND \"GuardianView\" IS NOT NULL)");
        });
        b.HasKey(i => i.Id);
        b.Property(i => i.Id).ValueGeneratedNever();
        b.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(i => i.EndedHow).HasConversion<string>().HasMaxLength(20);
        b.Ignore(i => i.AgeRange);
        b.Ignore(i => i.Template);
        b.Ignore(i => i.Settings);
        b.Ignore(i => i.Placement);
        b.Ignore(i => i.PartsSeenByGuardians);
        b.Ignore(i => i.IsVisibleToGuardians);
        b.Property(i => i.PlacementKind).HasConversion<string>().HasMaxLength(20);
        b.Property(i => i.AgeRangeCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(i => i.AgeRangeNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(i => i.AgeRangeNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(i => i.TemplateCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(i => i.TemplateNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(i => i.TemplateNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(i => i.Length).HasMaxLength(CatalogValueMaxLength);
        b.Property(i => i.BehaviourPlan).HasMaxLength(CatalogValueMaxLength);
        b.Property(i => i.TransitionPlan).HasMaxLength(CatalogValueMaxLength);
        b.Property(i => i.FamilyRole).HasMaxLength(CatalogValueMaxLength);
        b.Property(i => i.Consultation).HasMaxLength(CatalogValueMaxLength);
        b.Property(i => i.Version).IsRowVersion().IsNotAudited();

        // One of each per student, also when two are made at the same time.
        b.HasIndex(i => i.StudentId, "ux_ieps_one_draft").IsUnique().HasFilter("\"Status\" = 'Draft'");
        b.HasIndex(i => i.StudentId, "ux_ieps_one_active").IsUnique().HasFilter("\"Status\" = 'Active'");
        b.HasIndex(i => new { i.StudentId, i.CreatedAt });
        b.HasIndex(i => i.EducationalDiagnosisId);

        // Only one that was Active is prepared from, and such an IEP is never deleted.
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(i => i.PreparedFromId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(i => i.AgeRangeId);
        b.HasIndex(i => i.TemplateId);

        // For the job that reminds of it, and for those that look for the IEPs near their end and past it.
        b.HasIndex(i => i.ActivateBy).HasFilter("\"Status\" = 'Draft'");
        b.HasIndex(i => i.EndDate).HasFilter("\"Status\" = 'Active'");

        b.HasMany(i => i.Goals).WithOne().HasForeignKey(g => g.IepId);
        b.HasMany(i => i.Points).WithOne().HasForeignKey(p => p.IepId);
        b.HasMany(i => i.Objectives).WithOne().HasForeignKey(o => o.IepId);
        b.HasMany(i => i.PresentLevels).WithOne().HasForeignKey(l => l.IepId);
        b.HasMany(i => i.SessionForms).WithOne().HasForeignKey(f => f.IepId);

        // The optional sections.
        b.Ignore(i => i.FamilyContact);
        b.Property(i => i.FamilyContactHow).HasMaxLength(FamilyContact.ContactMaxLength);
        b.Property(i => i.FamilyContactHowOften).HasMaxLength(FamilyContact.ContactMaxLength);
        b.HasMany(i => i.Behaviours).WithOne().HasForeignKey(e => e.IepId);
        b.HasOne(i => i.Transition).WithOne().HasForeignKey<IepTransition>(t => t.IepId);
        b.HasMany(i => i.FamilyPractices).WithOne().HasForeignKey(p => p.IepId);
        b.HasMany(i => i.Consultations).WithOne().HasForeignKey(c => c.IepId);
    }
}

internal sealed class ActivationReminderConfiguration : IEntityTypeConfiguration<ActivationReminder>
{
    public void Configure(EntityTypeBuilder<ActivationReminder> b)
    {
        b.ToTable("activation_reminders");
        b.HasKey(r => r.IepId);
        b.Property(r => r.IepId).ValueGeneratedNever();
        b.HasOne<IndividualPlan>().WithOne().HasForeignKey<ActivationReminder>(r => r.IepId);
    }
}

internal sealed class EndNoticeConfiguration : IEntityTypeConfiguration<EndNotice>
{
    public void Configure(EntityTypeBuilder<EndNotice> b)
    {
        b.ToTable("end_notices");
        b.HasKey(n => new { n.IepId, n.EndDate });
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(n => n.IepId);
    }
}

internal sealed class ReassignmentNoticeConfiguration : IEntityTypeConfiguration<ReassignmentNotice>
{
    public void Configure(EntityTypeBuilder<ReassignmentNotice> b)
    {
        b.ToTable("reassignment_notices");
        b.HasKey(n => n.IepId);
        b.Property(n => n.IepId).ValueGeneratedNever();
        b.HasOne<IndividualPlan>().WithOne().HasForeignKey<ReassignmentNotice>(n => n.IepId);
    }
}

internal sealed class IepPrintingConfiguration : IEntityTypeConfiguration<IepPrinting>
{
    public void Configure(EntityTypeBuilder<IepPrinting> b)
    {
        b.ToTable("iep_printings");
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(p => p.IepId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>The IEP is gone, so nothing refers to it. The student and the people live in other schemas.</summary>
internal sealed class IepDeletionConfiguration : IEntityTypeConfiguration<IepDeletion>
{
    public void Configure(EntityTypeBuilder<IepDeletion> b)
    {
        b.ToTable("iep_deletions");
        b.HasKey(d => d.IepId);
        b.Property(d => d.IepId).ValueGeneratedNever();
        b.HasIndex(d => d.StudentId);
    }
}

internal sealed class ReviewReminderConfiguration : IEntityTypeConfiguration<ReviewReminder>
{
    public void Configure(EntityTypeBuilder<ReviewReminder> b)
    {
        // One for each term, whatever its end date is or was. The term lives in the schema of Education.
        b.ToTable("review_reminders");
        b.HasKey(r => new { r.IepId, r.TermId });
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(r => r.IepId);
    }
}

internal sealed class IepGoalConfiguration : IEntityTypeConfiguration<IepGoal>
{
    public void Configure(EntityTypeBuilder<IepGoal> b)
    {
        b.ToTable("iep_goals");
        b.HasKey(g => g.Id);
        b.Property(g => g.Id).ValueGeneratedNever();
        b.Ignore(g => g.Domain);
        b.Ignore(g => g.Subject);
        b.Ignore(g => g.Name);
        b.Property(g => g.DomainCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(g => g.DomainNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(g => g.DomainNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(g => g.SubjectCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(g => g.SubjectNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(g => g.SubjectNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);

        // One goal for a domain, or for a domain and a subject.
        b.HasIndex(g => new { g.IepId, g.DomainId, g.SubjectId }).IsUnique().AreNullsDistinct(false);
        b.HasIndex(g => g.DomainId);
        b.HasIndex(g => g.SubjectId);
    }
}

internal sealed class IepPointConfiguration : IEntityTypeConfiguration<IepPoint>
{
    public void Configure(EntityTypeBuilder<IepPoint> b)
    {
        b.ToTable("iep_points");
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.Property(p => p.NameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(p => p.NameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(p => p.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(p => p.UnitAr).HasMaxLength(50);
        b.Property(p => p.UnitEn).HasMaxLength(50);
        b.Property(p => p.Direction).HasMaxLength(20);
        b.HasOne<IepGoal>().WithMany().HasForeignKey(p => p.GoalId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<IepObjective>().WithMany().HasForeignKey(p => p.ObjectiveId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(p => new { p.IepId, p.SkillItemId }).IsUnique();
        b.HasIndex(p => p.SkillItemId);
    }
}

internal sealed class IepObjectiveConfiguration : IEntityTypeConfiguration<IepObjective>
{
    public void Configure(EntityTypeBuilder<IepObjective> b)
    {
        b.ToTable("iep_objectives", t =>
        {
            t.HasCheckConstraint("ck_iep_objectives_source", "(\"CatalogObjectiveId\" is null) = (\"OwnText\" is not null)");
            t.HasCheckConstraint("ck_iep_objectives_author", "\"OwnText\" is null or (\"AuthorId\" is not null and \"SentAt\" is not null)");

            // With the reason of a Supervisor, or with the code of the system.
            t.HasCheckConstraint(
                "ck_iep_objectives_rejected",
                "(\"RejectReason\" is not null or \"RejectCode\" is not null) = (\"OwnText\" is not distinct from 'Rejected') "
                + "and (\"RejectReason\" is null or \"RejectCode\" is null)");

            // A Pending objective has no status.
            t.HasCheckConstraint("ck_iep_objectives_pending", "coalesce(\"OwnText\", 'Approved') = 'Approved' or \"Status\" = 'NotStarted'");

            // What belongs to a mastery is there while it is Mastered, and only then.
            t.HasCheckConstraint(
                "ck_iep_objectives_mastered",
                "(\"Status\" = 'Mastered') = (\"MasteredAt\" is not null) and (\"MasteredAt\" is null) = (\"MasteredBy\" is null) "
                + "and (\"MasteredAt\" is null) = (\"RuleSinceMastery\" is null) "
                + "and (\"MasteredAt\" is not null or (\"MasteryReason\" is null and \"CheckOn\" is null and not \"IsCheckNotReached\"))");
            t.HasCheckConstraint("ck_iep_objectives_rule_met", "(\"Status\" = 'RuleMet') = (\"RuleMetAt\" is not null)");
            t.HasCheckConstraint("ck_iep_objectives_reopened", "(\"ReopenedAt\" is null) = (\"ReopenedOn\" is null)");
        });
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.Ignore(o => o.Strategy);
        b.Ignore(o => o.Performance);
        b.Ignore(o => o.IsReadOnly);
        b.Ignore(o => o.IsPending);
        b.Ignore(o => o.CurrentMastery);
        b.Ignore(o => o.WorkedOnSince);
        b.Ignore(o => o.CanNeedReview);
        b.Property(o => o.OwnText).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.RejectCode).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.RuleSinceMastery).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.MeasurementType).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.UnitAr).HasMaxLength(50);
        b.Property(o => o.UnitEn).HasMaxLength(50);
        b.Property(o => o.Direction).HasMaxLength(20);
        b.Property(o => o.StrategyCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(o => o.StrategyNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(o => o.StrategyNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.HasOne<IepGoal>().WithMany().HasForeignKey(o => o.GoalId).OnDelete(DeleteBehavior.NoAction);
        b.HasMany(o => o.Sources).WithOne().HasForeignKey(s => s.ObjectiveId);
        b.HasMany(o => o.Marks).WithOne().HasForeignKey(m => m.ObjectiveId);

        // An objective is on an IEP once, beside those that were stopped.
        b.HasIndex(o => new { o.IepId, o.CatalogObjectiveId }).IsUnique().HasFilter("\"Status\" <> 'Stopped'");
        b.HasIndex(o => o.CatalogObjectiveId);

        // One of the earlier IEP goes on here once.
        b.HasOne<IepObjective>().WithMany().HasForeignKey(o => o.CarriedOverFromId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(o => new { o.IepId, o.CarriedOverFromId }, "ux_iep_objectives_carried_over_once").IsUnique().HasFilter("\"CarriedOverFromId\" IS NOT NULL");
        b.HasIndex(o => o.StrategyId);

        // For the home page of the author.
        b.HasIndex(o => o.AuthorId).HasFilter("\"OwnText\" = 'Rejected'");
    }
}

internal sealed class IepObjectiveSourceConfiguration : IEntityTypeConfiguration<IepObjectiveSource>
{
    public void Configure(EntityTypeBuilder<IepObjectiveSource> b)
    {
        b.ToTable("iep_objective_sources");
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Ignore(s => s.Diagnosis);
        b.Property(s => s.DiagnosisCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(s => s.DiagnosisNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.DiagnosisNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(s => s.IepId);
        b.HasIndex(s => new { s.ObjectiveId, s.DiagnosisId }).IsUnique();
        b.HasIndex(s => s.DiagnosisId);
    }
}

internal sealed class ObjectiveMarkConfiguration : IEntityTypeConfiguration<ObjectiveMark>
{
    public void Configure(EntityTypeBuilder<ObjectiveMark> b)
    {
        // A baseline can have been taken away, so only that one can be without a value that it should have.
        b.ToTable("iep_objective_marks", t => t.HasCheckConstraint(
            "ck_iep_objective_marks_kind",
            "(\"Kind\" = 'MasteryRule') = (\"MasterySessions\" IS NOT NULL) AND (\"MasterySessions\" IS NULL) = (\"MasteryConsecutive\" IS NULL) "
            + "AND (\"Value\" IS NULL OR \"Kind\" IN ('Target', 'Baseline')) AND (\"Value\" IS NOT NULL OR \"Kind\" <> 'Target')"));
        b.HasKey(m => m.Id);
        b.Property(m => m.Id).ValueGeneratedNever();
        b.Property(m => m.Kind).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(m => new { m.ObjectiveId, m.At });
    }
}

internal sealed class ReviewFlagConfiguration : IEntityTypeConfiguration<ReviewFlag>
{
    public void Configure(EntityTypeBuilder<ReviewFlag> b)
    {
        // It cleared by itself or somebody dismissed it, not both. A dismissal has its note.
        b.ToTable("iep_review_flags", t =>
        {
            t.HasCheckConstraint("ck_iep_review_flags_closed", "\"ClearedAt\" IS NULL OR \"DismissedAt\" IS NULL");
            t.HasCheckConstraint(
                "ck_iep_review_flags_dismissed", "(\"DismissedAt\" IS NULL) = (\"DismissedBy\" IS NULL) AND (\"DismissedAt\" IS NULL) = (\"DismissNote\" IS NULL)");
            t.HasCheckConstraint(
                "ck_iep_review_flags_answered",
                "(\"AnsweredAt\" IS NULL) = (\"AnsweredBy\" IS NULL) AND (\"AnsweredAt\" IS NOT NULL OR \"AnswerNote\" IS NULL AND \"WaitsAgainAt\" IS NULL)");
        });
        b.HasKey(f => f.Id);
        b.Property(f => f.Id).ValueGeneratedNever();
        b.Ignore(f => f.IsOpen);
        b.Ignore(f => f.IsWaiting);
        b.Ignore(f => f.WaitsSince);
        b.Property(f => f.Kind).HasConversion<string>().HasMaxLength(20);
        b.HasOne<IepObjective>().WithMany().HasForeignKey(f => f.ObjectiveId);
        b.HasIndex(f => f.ObjectiveId);

        // One open flag of each rule. The lock of the student's IEPs sees to it first.
        b.HasIndex(f => new { f.ObjectiveId, f.Kind }, "ux_iep_review_flags_one_open").IsUnique().HasFilter("\"ClearedAt\" IS NULL AND \"DismissedAt\" IS NULL");
    }
}

internal sealed class PresentLevelConfiguration : IEntityTypeConfiguration<PresentLevel>
{
    public void Configure(EntityTypeBuilder<PresentLevel> b)
    {
        b.ToTable("iep_present_levels");
        b.HasKey(l => l.Id);
        b.Property(l => l.Id).ValueGeneratedNever();
        b.Ignore(l => l.Domain);
        b.Property(l => l.DomainCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(l => l.DomainNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(l => l.DomainNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.HasIndex(l => new { l.IepId, l.DomainId }).IsUnique();
        b.HasIndex(l => l.DomainId);
    }
}

internal sealed class IepHistoryEntryConfiguration : IEntityTypeConfiguration<IepHistoryEntry>
{
    public void Configure(EntityTypeBuilder<IepHistoryEntry> b)
    {
        b.ToTable("iep_history");
        b.HasKey(h => h.Id);
        b.Property(h => h.Id).ValueGeneratedNever();
        b.Property(h => h.Kind).HasConversion<string>().HasMaxLength(40);
        b.Property(h => h.Changes).HasColumnType("jsonb");
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(h => h.IepId);
        b.HasIndex(h => new { h.IepId, h.DoneAt });
    }
}
