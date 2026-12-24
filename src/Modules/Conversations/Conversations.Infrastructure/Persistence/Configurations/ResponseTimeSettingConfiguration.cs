using BuildingBlocks.Auditing;
using Conversations.Domain.BranchInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Conversations.Infrastructure.Persistence.Configurations;

internal sealed class ResponseTimeSettingConfiguration : IEntityTypeConfiguration<ResponseTimeSetting>
{
    public void Configure(EntityTypeBuilder<ResponseTimeSetting> b)
    {
        b.ToTable("response_time");
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.Version).IsRowVersion().IsNotAudited();
    }
}
