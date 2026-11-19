using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Identity.Infrastructure.Persistence;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can build <see cref="IdentityModuleDbContext"/> without
/// running the host. The connection string here is never used at runtime.</summary>
internal sealed class IdentityModuleDbContextFactory : IDesignTimeDbContextFactory<IdentityModuleDbContext>
{
    public IdentityModuleDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<IdentityModuleDbContext> builder = new DbContextOptionsBuilder<IdentityModuleDbContext>()
            .UseNpgsql("Host=localhost;Port=5433;Database=masara;Username=postgres;Password=postgres");

        return new IdentityModuleDbContext(builder.Options);
    }
}
