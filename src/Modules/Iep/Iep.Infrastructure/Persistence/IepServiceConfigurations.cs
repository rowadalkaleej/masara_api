using BuildingBlocks.Definitions;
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
        b.ToTable("iep_sessions", t => t.HasCheckConstraint("ck_iep_sessions_numbers", "\"Number\" > 0 AND \"Minutes\" > 0"));
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.Priority).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.Version).IsRowVersion();

        // Neither a service nor a Room is deleted while a session names it.
        b.HasOne<SessionService>().WithMany().HasForeignKey(s => s.SessionServiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Room>().WithMany().HasForeignKey(s => s.RoomId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(s => new { s.SessionServiceId, s.PlannedDate });
        b.HasIndex(s => s.ProviderId);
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
