using System.Net;
using System.Reflection;
using System.Text.Json;
using BuildingBlocks.Web;
using Integration.Tests.Acceptance;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.EducationalFoundation;

/// <summary>The starter seed (D9): the BRD's examples, unreviewed, created once and never re-created after a delete.</summary>
public sealed class StarterSeedTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task StarterSeed_CreatesTheBrdExamplesOnce_AndNeverRecreatesADeletedOne()
    {
        await SeedStarterAsync(Factory);
        using HttpClient ahmed = await AhmedAsync();

        JsonElement stages = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/stages?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(7, stages.GetProperty("totalCount").GetInt32());
        JsonElement grades = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/grades?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(15, grades.GetProperty("totalCount").GetInt32());

        JsonElement skills = await (await ahmed.GetAsync(TestApi.Url("/api/v1/catalog/skills?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(8, skills.GetProperty("totalCount").GetInt32());
        JsonElement unreviewed = await (await ahmed.GetAsync(TestApi.Url("/api/v1/catalog/skills?review=needed&pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(8, unreviewed.GetProperty("totalCount").GetInt32());

        JsonElement methods = await (await ahmed.GetAsync(TestApi.Url("/api/v1/catalog/measurement-methods/lookup?search=ACH"))).ReadAsync<JsonElement>();
        Guid achievement = methods.EnumerateArray().Single(m => m.GetProperty("code").GetString() == "ACH").GetProperty("id").GetGuid();
        JsonElement method = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/catalog/measurement-methods/{achievement}"))).ReadAsync<JsonElement>();
        Assert.True(Guid.TryParse(method.GetProperty("attributes").GetProperty("scale").GetString(), out _));

        // An unused seeded definition the administrators delete stays deleted when the seed runs again.
        JsonElement subjects = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/subjects/lookup?search=CMP"))).ReadAsync<JsonElement>();
        Guid computer = subjects.EnumerateArray().Single(s => s.GetProperty("code").GetString() == "CMP").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"/api/v1/education/subjects/{computer}"))).StatusCode);

        await SeedStarterAsync(Factory);
        JsonElement after = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/subjects?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(8, after.GetProperty("totalCount").GetInt32());
        JsonElement skillsAfter = await (await ahmed.GetAsync(TestApi.Url("/api/v1/catalog/skills?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(8, skillsAfter.GetProperty("totalCount").GetInt32());
    }

    internal static async Task SeedStarterAsync(ApiFactory factory, bool education = true)
    {
        IConfiguration enabled = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:CatalogStarter"] = "true",
            ["Seed:EducationStarter"] = education ? "true" : "false",
        }).Build();
        IReadOnlyList<IModule> modules = ModuleDiscovery.DiscoverModules(
            [Assembly.Load("Catalog.Infrastructure"), Assembly.Load("Education.Infrastructure")]);
        using IServiceScope scope = factory.Services.CreateScope();
        OverridingProvider services = new(scope.ServiceProvider, enabled);
        foreach (IModule module in modules.OrderBy(m => m.SeedOrder))
        {
            await module.SeedAsync(services);
        }
    }

    private sealed class OverridingProvider(IServiceProvider inner, IConfiguration configuration) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IConfiguration) ? configuration : inner.GetService(serviceType);
    }
}
