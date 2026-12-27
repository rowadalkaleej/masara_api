using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Iep.Domain.Ieps;
using Iep.Domain.Rooms;
using Iep.Domain.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

/// <summary>The people live in Identity's schema: referenced by id, checked in code.</summary>
internal sealed class SessionServiceConfiguration : IEntityTypeConfiguration<SessionService>
{
    public void Configure(EntityTypeBuilder<SessionService> b)
    {
        b.ToTable("iep_session_services", t =>
        {
            t.HasCheckConstraint("ck_iep_session_services_dates", "\"EndDate\" >= \"StartDate\"");
            t.HasCheckConstraint("ck_iep_session_services_numbers", "\"SessionsPerWeek\" > 0 AND \"SessionMinutes\" > 0 AND \"TotalByHand\" > 0");

            // The extra ones are counted beside a calculated total only.
            t.HasCheckConstraint("ck_iep_session_services_extra", "\"ExtraSessions\" >= 0 AND (\"ExtraSessions\" = 0 OR \"TotalByHand\" IS NULL)");
        });
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Ignore(s => s.Entry);
        b.Property(s => s.ServiceCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(s => s.ServiceNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.ServiceNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.EntryMode).HasConversion<string>().HasMaxLength(20);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(s => s.IepId);
        b.HasIndex(s => s.IepId);
        b.HasIndex(s => s.ServiceId);
    }
}

internal sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> b)
    {
        // ux_iep_sessions_number (a number once in a service) is checked when the transaction ends, because renumbering gives a number to one row
        // before the other lets go of it. Only a constraint can wait, so it is raw SQL in the migration.
        b.ToTable("iep_sessions", t =>
        {
            t.HasCheckConstraint("ck_iep_sessions_numbers", "\"Number\" > 0 AND \"Minutes\" > 0");
            t.HasCheckConstraint(
                "ck_iep_sessions_actual_minutes", $"\"ActualMinutes\" IS NULL OR \"ActualMinutes\" BETWEEN 1 AND {Session.MaxActualMinutes}");

            // Nothing is recorded before the start, and from then on somebody recorded it.
            t.HasCheckConstraint(
                "ck_iep_sessions_planned",
                "\"Status\" <> 'Planned' OR (\"RecordedBy\" IS NULL AND \"HeldDate\" IS NULL AND \"ActualMinutes\" IS NULL AND \"SessionNote\" IS NULL "
                + "AND \"InternalNote\" IS NULL)");
            t.HasCheckConstraint("ck_iep_sessions_recorded", "\"Status\" NOT IN ('Draft', 'Incomplete', 'Complete') OR \"RecordedBy\" IS NOT NULL");
            t.HasCheckConstraint("ck_iep_sessions_running", "\"RunningSince\" IS NULL OR \"Status\" = 'Draft'");
            t.HasCheckConstraint(
                "ck_iep_sessions_signed",
                "(\"Status\" IN ('Incomplete', 'Complete')) = (\"SignedBy\" IS NOT NULL) AND (\"SignedBy\" IS NULL) = (\"SignedAt\" IS NULL)");

            // Who completed it is only there when it was signed as Incomplete before.
            t.HasCheckConstraint(
                "ck_iep_sessions_complete",
                "(\"Status\" <> 'Complete' OR (\"HeldDate\" IS NOT NULL AND \"ActualMinutes\" IS NOT NULL)) "
                + "AND (\"CompletedBy\" IS NULL) = (\"CompletedAt\" IS NULL) AND (\"CompletedBy\" IS NULL OR \"Status\" = 'Complete')");
        });
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.Priority).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.Version).IsRowVersion();
        b.Ignore(s => s.Missing);
        b.Ignore(s => s.StartRefusal);
        b.Ignore(s => s.UndoStartRefusal);
        b.Ignore(s => s.RecordRefusal);
        b.Ignore(s => s.SignRefusal);
        b.Ignore(s => s.CompleteRefusal);

        // A result that is cleared is deleted, and the database deletes no session that has one.
        b.HasMany(s => s.Results).WithOne().HasForeignKey(r => r.SessionId).OnDelete(DeleteBehavior.ClientCascade);

        // Neither a service nor a Room is deleted while a session names it.
        b.HasOne<SessionService>().WithMany().HasForeignKey(s => s.SessionServiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Room>().WithMany().HasForeignKey(s => s.RoomId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(s => new { s.SessionServiceId, s.PlannedDate });
        b.HasIndex(s => s.ProviderId);
    }
}

internal sealed class SessionResultConfiguration : IEntityTypeConfiguration<SessionResult>
{
    public void Configure(EntityTypeBuilder<SessionResult> b)
    {
        // FK_iep_session_results_measure (the measurement type is that of the objective, which therefore keeps it) is raw SQL in the migration: EF
        // would need a key of the objective with the type in it, and then never lets the type change.
        b.ToTable("iep_session_results", t => t.HasCheckConstraint(
            "ck_iep_session_results_shape",
            "CASE \"MeasurementType\" "
            + $"WHEN 'Rating' THEN \"Score\" IS NOT NULL AND \"Score\" BETWEEN {CatalogDefinitions.LowestRating} AND {CatalogDefinitions.HighestRating} "
            + "AND \"Quantity\" IS NULL AND \"Correct\" IS NULL AND \"Attempts\" IS NULL AND \"HelpGiven\" IS NULL "
            + $"WHEN 'Quantity' THEN \"Quantity\" IS NOT NULL AND \"Quantity\" BETWEEN 0 AND {IepObjective.MaxQuantity} AND \"Score\" IS NULL "
            + "AND \"Correct\" IS NULL AND \"Attempts\" IS NULL "
            + "WHEN 'PercentCorrect' THEN \"Correct\" IS NOT NULL AND \"Attempts\" IS NOT NULL AND \"Attempts\" >= 1 AND \"Correct\" BETWEEN 0 AND \"Attempts\" "
            + "AND \"Score\" IS NULL AND \"Quantity\" IS NULL "
            + "ELSE FALSE END"));

        // One result for each objective in a session.
        b.HasKey(r => new { r.SessionId, r.ObjectiveId });
        b.Ignore(r => r.Value);
        b.Property(r => r.MeasurementType).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.HelpGiven).HasConversion<string>().HasMaxLength(20);
        b.HasOne<IepObjective>().WithMany().HasForeignKey(r => r.ObjectiveId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SupportServiceConfiguration : IEntityTypeConfiguration<SupportService>
{
    public void Configure(EntityTypeBuilder<SupportService> b)
    {
        b.ToTable("iep_support_services", t =>
        {
            t.HasCheckConstraint("ck_iep_support_services_dates", "\"EndDate\" >= \"StartDate\"");

            // One that nobody suggested is part of the IEP from the start.
            t.HasCheckConstraint("ck_iep_support_services_added", "\"SuggestionId\" IS NOT NULL OR \"AddedAt\" IS NOT NULL");
        });
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Ignore(s => s.Entry);
        b.Property(s => s.ServiceCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(s => s.ServiceNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.ServiceNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.OutsideCentre).HasMaxLength(SupportService.CentreMaxLength);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(s => s.IepId);

        // A suggestion is for one service.
        b.HasOne<IepSuggestion>().WithOne().HasForeignKey<SupportService>(s => s.SuggestionId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(s => s.IepId);
        b.HasIndex(s => s.ServiceId);
    }
}

internal sealed class IepSuggestionConfiguration : IEntityTypeConfiguration<IepSuggestion>
{
    public void Configure(EntityTypeBuilder<IepSuggestion> b)
    {
        // Decided once and at some moment: by somebody, or rejected by the system with a code.
        b.ToTable("iep_suggestions", t => t.HasCheckConstraint(
            "ck_iep_suggestions_decided",
            "(\"Status\" = 'Waiting') = (\"DecidedAt\" IS NULL) AND (\"DecidedBy\" IS NULL) = (\"DecidedAt\" IS NULL OR \"RejectCode\" IS NOT NULL) "
            + "AND (\"RejectCode\" IS NULL OR \"Status\" = 'Rejected')"));
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.Kind).HasConversion<string>().HasMaxLength(30);
        b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.RejectCode).HasConversion<string>().HasMaxLength(20);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(s => s.IepId);
        b.HasIndex(s => s.IepId);
    }
}

internal sealed class MedicalSupportConfiguration : IEntityTypeConfiguration<MedicalSupport>
{
    public void Configure(EntityTypeBuilder<MedicalSupport> b)
    {
        b.ToTable("iep_medical_support");
        b.HasKey(m => m.IepId);
        b.Property(m => m.IepId).ValueGeneratedNever();
        b.HasOne<IndividualPlan>().WithOne().HasForeignKey<MedicalSupport>(m => m.IepId);
    }
}
