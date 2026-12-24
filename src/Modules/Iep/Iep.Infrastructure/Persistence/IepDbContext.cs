using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Iep.Domain.Absences;
using Iep.Domain.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

/// <summary>
/// The Iep module's only DbContext, owning the <c>iep</c> schema. The shared outbox and audit tables are mapped so writes
/// and their audit rows commit together, but are excluded from these migrations (<c>SharedDbContext</c> owns them).
/// </summary>
internal sealed class IepDbContext(DbContextOptions<IepDbContext> options) : DbContext(options)
{
    public const string Schema = "iep";

    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<TeacherAbsence> TeacherAbsences => Set<TeacherAbsence>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IepDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> b)
    {
        b.ToTable("rooms");
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.Name).HasMaxLength(Room.NameMaxLength).IsRequired();
        b.Property(r => r.Version).IsRowVersion().IsNotAudited();
        // ux_rooms_active_name (one active Room per name, whatever its case) is on lower("Name"), so it is raw SQL in the migration.
        b.HasIndex(r => r.BranchId);
    }
}

/// <summary>The teacher or specialist lives in Identity's schema: referenced by id, checked in code.</summary>
internal sealed class TeacherAbsenceConfiguration : IEntityTypeConfiguration<TeacherAbsence>
{
    public void Configure(EntityTypeBuilder<TeacherAbsence> b)
    {
        b.ToTable("teacher_absences", t => t.HasCheckConstraint("ck_teacher_absences_dates", "\"EndDate\" >= \"StartDate\""));
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).ValueGeneratedNever();
        b.HasIndex(a => new { a.BranchId, a.TeacherId, a.StartDate });
    }
}
