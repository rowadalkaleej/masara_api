using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Iep.Infrastructure.Persistence;

/// <summary>Design-time only, for <c>dotnet ef migrations add</c>. The connection string is never used at runtime.</summary>
internal sealed class IepDbContextFactory : IDesignTimeDbContextFactory<IepDbContext>
{
    public IepDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<IepDbContext> builder = new DbContextOptionsBuilder<IepDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=masara;Username=postgres;Password=postgres");

        return new IepDbContext(builder.Options);
    }
}
