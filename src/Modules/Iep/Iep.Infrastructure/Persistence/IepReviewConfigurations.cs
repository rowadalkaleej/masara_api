using Iep.Domain.Ieps;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

internal sealed class IepReviewConfiguration : IEntityTypeConfiguration<IepReview>
{
    public void Configure(EntityTypeBuilder<IepReview> b)
    {
        b.ToTable("iep_reviews", t => t.HasCheckConstraint("ck_iep_reviews_corrected", "(\"CorrectedAt\" IS NULL) = (\"CorrectedBy\" IS NULL)"));
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Ignore(r => r.Name);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(r => r.IepId);
        b.HasMany(r => r.Decisions).WithOne().HasForeignKey(d => d.ReviewId);
        b.HasMany(r => r.Views).WithOne().HasForeignKey(v => v.ReviewId);
    }
}

internal sealed class IepReviewDecisionConfiguration : IEntityTypeConfiguration<IepReviewDecision>
{
    public void Configure(EntityTypeBuilder<IepReviewDecision> b)
    {
        b.ToTable("iep_review_decisions");
        b.HasKey(d => d.Id);
        b.Property(d => d.Id).ValueGeneratedNever();
        b.Property(d => d.Decision).HasConversion<string>().HasMaxLength(20);
        b.HasOne<IepGoal>().WithMany().HasForeignKey(d => d.GoalId).OnDelete(DeleteBehavior.NoAction);

        // One for each goal.
        b.HasIndex(d => new { d.ReviewId, d.GoalId }).IsUnique();
    }
}

internal sealed class IepReviewViewConfiguration : IEntityTypeConfiguration<IepReviewView>
{
    public void Configure(EntityTypeBuilder<IepReviewView> b)
    {
        b.ToTable("iep_review_views");
        b.HasKey(v => v.Id);
        b.Property(v => v.Id).ValueGeneratedNever();

        // One for each care team member.
        b.HasIndex(v => new { v.ReviewId, v.AuthorId }).IsUnique();
    }
}

internal sealed class ReviewFileConfiguration : IEntityTypeConfiguration<ReviewFile>
{
    public void Configure(EntityTypeBuilder<ReviewFile> b)
    {
        b.IsFileOfAPart("iep_review_files");

        // Only a file that is no longer in use outlives its review.
        b.ToTable(t => t.HasCheckConstraint("ck_iep_review_files_current", "\"ReviewId\" IS NOT NULL OR \"ReplacedAt\" IS NOT NULL"));
        b.HasOne<IepReview>().WithMany().HasForeignKey(f => f.ReviewId).OnDelete(DeleteBehavior.Restrict);

        // One at a time, beside those that were replaced.
        b.HasIndex(f => f.ReviewId, "ux_iep_review_files_one_current").IsUnique().HasFilter("\"ReplacedAt\" IS NULL");
        b.HasIndex(f => f.ReviewId);
    }
}

internal sealed class ReviewFileOpeningConfiguration : IEntityTypeConfiguration<ReviewFileOpening>
{
    public void Configure(EntityTypeBuilder<ReviewFileOpening> b) => b.IsOpeningOf<ReviewFileOpening, ReviewFile>("iep_review_file_openings", "ReviewFileId");
}
