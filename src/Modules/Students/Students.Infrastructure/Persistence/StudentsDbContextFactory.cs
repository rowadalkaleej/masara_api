using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Students.Infrastructure.Persistence;

/// <summary>Design-time only, for <c>dotnet ef migrations add</c>. The connection string is never used at runtime.</summary>
internal sealed class StudentsDbContextFactory : IDesignTimeDbContextFactory<StudentsDbContext>
{
    public StudentsDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<StudentsDbContext> builder = new DbContextOptionsBuilder<StudentsDbContext>()
            .UseNpgsql("Host=localhost;Port=5433;Database=masara;Username=postgres;Password=postgres");

        return new StudentsDbContext(builder.Options);
    }
}
