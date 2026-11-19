using System.Net;
using BuildingBlocks;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests;

public class HostSmokeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Health_IsAnonymousAndHealthy()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync(new Uri("/health", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedRoute_WithoutToken_Returns401()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync(new Uri("/api/me", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Host_RegistersAllThreeModules()
    {
        IEnumerable<IModulePermissions> modules = factory.Services.GetServices<IModulePermissions>();

        Assert.Equal(["Identity", "Organization", "Configuration"], modules.Select(m => m.Module));
    }
}
