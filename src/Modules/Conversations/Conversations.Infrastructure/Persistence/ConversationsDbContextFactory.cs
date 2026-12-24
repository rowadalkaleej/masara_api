using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Conversations.Infrastructure.Persistence;

/// <summary>Design-time only, for <c>dotnet ef migrations add</c>. The connection string is never used at runtime.</summary>
internal sealed class ConversationsDbContextFactory : IDesignTimeDbContextFactory<ConversationsDbContext>
{
    public ConversationsDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<ConversationsDbContext> builder = new DbContextOptionsBuilder<ConversationsDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=masara;Username=postgres;Password=postgres");

        return new ConversationsDbContext(builder.Options);
    }
}
