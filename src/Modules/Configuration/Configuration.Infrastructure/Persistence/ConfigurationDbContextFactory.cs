using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Configuration.Infrastructure.Persistence;

/// <summary>Design-time only, so <c>dotnet ef migrations add</c> can build <see cref="ConfigurationDbContext"/> without
/// running the host. The connection string here is never used at runtime.</summary>
internal sealed class ConfigurationDbContextFactory : IDesignTimeDbContextFactory<ConfigurationDbContext>
{
    public ConfigurationDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<ConfigurationDbContext> builder = new DbContextOptionsBuilder<ConfigurationDbContext>()
            .UseNpgsql("Host=localhost;Port=5433;Database=masara;Username=postgres;Password=postgres");

        return new ConfigurationDbContext(builder.Options);
    }
}
