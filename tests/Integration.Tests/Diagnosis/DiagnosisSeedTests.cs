using System.Net;
using System.Reflection;
using System.Text.Json;
using BuildingBlocks.Web;
using Integration.Tests.Acceptance;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Integration.Tests.Diagnosis.DiagnosisDefinitionTests;

namespace Integration.Tests.Diagnosis;

/// <summary>Plan A9 (R9): the starter catalogue, unreviewed; the four diagnoses of the school's sheet active and the
/// rest inactive; metrics linked to Catalog skills; written once and never re-created after a delete.</summary>
public sealed class DiagnosisSeedTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task StarterCatalogue_IsSeededOnce_WithMetricsAndTheFourActiveDiagnoses()
    {
        await SeedStarterAsync();
        using HttpClient ahmed = await AhmedAsync();

        JsonElement all = await Get(ahmed, $"{Dx}/diagnoses?pageSize=100");
        Assert.Equal(34, all.GetProperty("totalCount").GetInt32());
        JsonElement active = await Get(ahmed, $"{Dx}/diagnoses?status=Active&pageSize=100");
        Assert.Equal(["ADHD", "ASD", "ID", "SLD"], [.. active.GetProperty("items").EnumerateArray().Select(d => d.GetProperty("code").GetString()!).Order()]);
        Assert.All(all.GetProperty("items").EnumerateArray(), d => Assert.Equal(JsonValueKind.Null, d.GetProperty("reviewedAt").ValueKind));

        Guid asd = all.GetProperty("items").EnumerateArray().Single(d => d.GetProperty("code").GetString() == "ASD").GetProperty("id").GetGuid();
        JsonElement details = await Get(ahmed, $"{Dx}/diagnoses/{asd}");
        Assert.Equal(2, details.GetProperty("scales").GetArrayLength());
        JsonElement metrics = await Get(ahmed, $"{Dx}/diagnoses/{asd}/metrics");
        Assert.Equal(10, metrics.GetArrayLength());
        JsonElement core = await Get(ahmed, $"{Dx}/core-metrics");
        Assert.Equal(63, core.GetArrayLength());
        Assert.Contains(core.EnumerateArray(), m => m.GetProperty("scaleCode").GetString() == "WMG-3" && m.GetProperty("discipline").GetString() == "PhysicalTherapy");

        JsonElement instruments = await Get(ahmed, $"{Dx}/instruments");
        Assert.Equal(36, instruments.GetArrayLength());
        JsonElement noor = await Get(ahmed, $"{Dx}/noor-categories");
        Assert.Equal(13, noor.GetArrayLength());

        // A seeded diagnosis the administrators delete stays deleted when the seed runs again.
        Guid voice = all.GetProperty("items").EnumerateArray().Single(d => d.GetProperty("code").GetString() == "VOICE").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"{Dx}/diagnoses/{voice}"))).StatusCode);
        await SeedStarterAsync();
        Assert.Equal(33, (await Get(ahmed, $"{Dx}/diagnoses?pageSize=100")).GetProperty("totalCount").GetInt32());
        Assert.Equal(63, (await Get(ahmed, $"{Dx}/core-metrics")).GetArrayLength());
    }

    private static async Task<JsonElement> Get(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(url));
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsync<JsonElement>();
    }

    private async Task SeedStarterAsync()
    {
        IConfiguration enabled = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Seed:CatalogStarter"] = "true" }).Build();
        IReadOnlyList<IModule> modules = ModuleDiscovery.DiscoverModules([Assembly.Load("Catalog.Infrastructure"), Assembly.Load("Diagnosis.Infrastructure")]);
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
