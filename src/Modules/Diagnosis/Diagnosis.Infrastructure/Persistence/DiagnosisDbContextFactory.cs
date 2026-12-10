using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Diagnosis.Infrastructure.Persistence;

/// <summary>Design-time only, for <c>dotnet ef migrations add</c>. The connection string is never used at runtime.</summary>
internal sealed class DiagnosisDbContextFactory : IDesignTimeDbContextFactory<DiagnosisDbContext>
{
    public DiagnosisDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<DiagnosisDbContext> builder = new DbContextOptionsBuilder<DiagnosisDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=masara;Username=postgres;Password=postgres");

        return new DiagnosisDbContext(builder.Options);
    }
}
