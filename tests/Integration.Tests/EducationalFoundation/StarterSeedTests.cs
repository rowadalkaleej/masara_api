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
        await SeedStarterAsync();
        using HttpClient ahmed = await AhmedAsync();

        JsonElement stages = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/stages?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(7, stages.GetProperty("totalCount").GetInt32());
        JsonElement grades = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/grades?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(15, grades.GetProperty("totalCount").GetInt32());
        JsonElement specializations = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/specializations?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(12, specializations.GetProperty("totalCount").GetInt32());

        // Diagnosis v2 step 1 (D6): 14 top categories and 34 diagnoses, every diagnosis a Draft (D5).
        JsonElement tree = await (await ahmed.GetAsync(TestApi.Url("/api/v1/diagnosis/categories/tree"))).ReadAsync<JsonElement>();
        Assert.Equal(14, tree.GetArrayLength());
        JsonElement diagnoses = await (await ahmed.GetAsync(TestApi.Url("/api/v1/diagnosis/diagnoses?pageSize=100"))).ReadAsync<JsonElement>();
        Assert.Equal(34, diagnoses.GetProperty("totalCount").GetInt32());
        Assert.All(diagnoses.GetProperty("items").EnumerateArray(), d => Assert.Equal("Draft", d.GetProperty("status").GetString()));
        JsonElement slow = diagnoses.GetProperty("items").EnumerateArray().Single(d => d.GetProperty("code").GetString() == "SLOW");
        Assert.Equal("SchoolConcern", slow.GetProperty("nature").GetString());

        // An unused seeded definition the administrators delete stays deleted when the seed runs again.
        JsonElement subjects = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/subjects/lookup?search=CMP"))).ReadAsync<JsonElement>();
        Guid computer = subjects.EnumerateArray().Single(s => s.GetProperty("code").GetString() == "CMP").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"/api/v1/education/subjects/{computer}"))).StatusCode);
        Guid voice = slow.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"/api/v1/diagnosis/diagnoses/{voice}"))).StatusCode);

        await SeedStarterAsync();
        JsonElement after = await (await ahmed.GetAsync(TestApi.Url("/api/v1/education/subjects?pageSize=50"))).ReadAsync<JsonElement>();
        Assert.Equal(8, after.GetProperty("totalCount").GetInt32());
        JsonElement diagnosesAfter = await (await ahmed.GetAsync(TestApi.Url("/api/v1/diagnosis/diagnoses?pageSize=100"))).ReadAsync<JsonElement>();
        Assert.Equal(33, diagnosesAfter.GetProperty("totalCount").GetInt32());
    }

    private async Task SeedStarterAsync()
    {
        IConfiguration enabled = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:DiagnosisStarter"] = "true",
            ["Seed:EducationStarter"] = "true",
        }).Build();
        IReadOnlyList<IModule> modules = ModuleDiscovery.DiscoverModules(
            [Assembly.Load("Diagnosis.Infrastructure"), Assembly.Load("Education.Infrastructure")]);
        using IServiceScope scope = Factory.Services.CreateScope();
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
