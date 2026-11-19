using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Organization.Infrastructure.Persistence;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can build <see cref="OrganizationDbContext"/> without
/// running the host. The connection string here is never used at runtime.</summary>
internal sealed class OrganizationDbContextFactory : IDesignTimeDbContextFactory<OrganizationDbContext>
{
    public OrganizationDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<OrganizationDbContext> builder = new DbContextOptionsBuilder<OrganizationDbContext>()
            .UseNpgsql("Host=localhost;Port=5433;Database=masara;Username=postgres;Password=postgres");

        return new OrganizationDbContext(builder.Options);
    }
}
