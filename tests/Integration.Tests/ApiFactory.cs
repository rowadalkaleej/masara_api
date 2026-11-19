using BuildingBlocks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Integration.Tests;

/// <summary>
/// Boots the real host in-process. No database is touched by the routes tested so far, so none is
/// started; background loops are switched off so nothing polls one. When the first module needs real
/// persistence, add a PostgreSQL Testcontainer here and point ConnectionStrings:DefaultConnection at it.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("JwtSettings:Key", "integration-tests-signing-key-at-least-32-bytes-long");
        builder.UseSetting(BackgroundLoops.EnabledKey, "false");
    }
}
