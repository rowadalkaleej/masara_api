using Identity.Domain.Access;
using Identity.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

internal sealed class SupervisorAppointmentConfiguration : IEntityTypeConfiguration<SupervisorAppointment>
{
    public void Configure(EntityTypeBuilder<SupervisorAppointment> builder)
    {
        builder.ToTable("supervisor_appointments");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.UserId, a.BranchId }).IsUnique().HasDatabaseName("ux_supervisor_appointments_user_branch");
        builder.HasIndex(a => a.BranchId);
    }
}
