using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Configuration;

/// <summary>C4: OpenAPI, the authorization of every route, and query counts that do not grow with the data.</summary>
[Collection(ApiCollection.Name)]
public sealed class ConfigurationHardeningTests(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task OpenApi_ListsEveryConfigurationEndpoint()
    {
        using HttpClient client = factory.CreateClient();

        JsonElement document = await (await client.GetAsync(TestApi.Url("/openapi/v1.json"))).ReadAsync<JsonElement>();
        string[] paths = [.. document.GetProperty("paths").EnumerateObject().Select(p => p.Name)];

        foreach (string expected in new[]
        {
            "/api/v1/configuration/categories", "/api/v1/configuration/settings/global",
            "/api/v1/configuration/settings/branches/{branchId}", "/api/v1/configuration/settings/effective",
            "/api/v1/configuration/settings/public", "/api/v1/configuration/settings/{key}/global",
            "/api/v1/configuration/settings/{key}/branches/{branchId}",
            "/api/v1/configuration/history",
        })
        {
            Assert.Contains(expected, paths);
        }
    }

    [Fact]
    [Trait("Category", "Lists")]
    public void EveryConfigurationRoute_NeedsAPermission_ExceptTheTwoForTheShellAndTheNoticeOfTheClosedPortal()
    {
        IEnumerable<RouteEndpoint> routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/v1/configuration", StringComparison.Ordinal) == true);

        Dictionary<string, string> rules = [];
        foreach (RouteEndpoint route in routes)
        {
            string method = route.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods[0] ?? "?";
            string rule = route.Metadata.GetMetadata<IAllowAnonymous>() is not null ? "anonymous"
                : route.Metadata.GetOrderedMetadata<IAuthorizationRequirementData>()
                    .SelectMany(d => d.GetRequirements()).OfType<BuildingBlocks.Web.Authorization.HasPermissionAttribute>()
                    .Select(p => p.Permission).SingleOrDefault()
                ?? (route.Metadata.GetMetadata<IAuthorizeData>() is not null ? "signed-in" : "none");
            rules[$"{method} {route.RoutePattern.RawText!.TrimEnd('/')}"] = rule;
        }

        Assert.Equal(14, rules.Count);
        Assert.Equal("anonymous", rules["GET /api/v1/configuration/settings/public"]);
        Assert.Equal("signed-in", rules["GET /api/v1/configuration/settings/effective"]);
        Assert.Equal("configuration.settings.update_global", rules["PUT /api/v1/configuration/settings/{key}/global"]);
        Assert.Equal("configuration.settings.manage_branch_overrides", rules["PUT /api/v1/configuration/settings/{key}/branches/{branchId:guid}"]);
        Assert.Equal("configuration.history.view", rules["GET /api/v1/configuration/history"]);
        Assert.Equal("configuration.guardian_portal.manage", rules["GET /api/v1/configuration/guardian-portal"]);
        Assert.Equal("configuration.guardian_portal.manage", rules["POST /api/v1/configuration/guardian-portal/close"]);
        Assert.Equal("configuration.guardian_portal.manage", rules["POST /api/v1/configuration/guardian-portal/open"]);
        Assert.Equal("configuration.guardian_portal.manage", rules["PUT /api/v1/configuration/guardian-portal/note"]);
        Assert.Equal("anonymous", rules["GET /api/v1/configuration/guardian-portal/notice"]);
        Assert.Equal(3, rules.Values.Count(r => r is "anonymous" or "signed-in"));
        Assert.DoesNotContain("none", rules.Values);
    }

    [Fact]
    public async Task TheSettingsScreens_RunOneQuery_WhateverTheNumberOfStoredValues()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using QueryCounter queries = new("ConfigurationDbContext");

        await ahmed.GetAsync(TestApi.Url($"/api/v1/configuration/settings/branches/{riyadh}"));
        int empty = queries.Count;
        foreach ((string key, object value) in new (string, object)[]
        {
            ("localization.defaultLanguage", "en"), ("localization.timeZone", "Asia/Dubai"), ("localization.calendar", "hijri"),
            ("localization.weekStartDay", "saturday"), ("localization.dateFormat", "yyyy-MM-dd"),
        })
        {
            await ahmed.PutAsJsonAsync(TestApi.Url($"/api/v1/configuration/settings/{key}/global"), new { value });
            await ahmed.PutAsJsonAsync(TestApi.Url($"/api/v1/configuration/settings/{key}/branches/{riyadh}"), new { value });
        }

        queries.Reset();
        HttpResponseMessage full = await ahmed.GetAsync(TestApi.Url($"/api/v1/configuration/settings/branches/{riyadh}"));

        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        Assert.Equal(1, empty);
        Assert.Equal(1, queries.Count);
    }

    [Fact]
    public async Task TheShellsEffectiveSettings_AreOneQuery_ThenServedFromTheCache()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        using QueryCounter queries = new("ConfigurationDbContext");

        await sara.GetAsync(TestApi.Url("/api/v1/configuration/settings/effective"));
        int first = queries.Count;
        queries.Reset();
        await sara.GetAsync(TestApi.Url("/api/v1/configuration/settings/effective"));

        Assert.Equal(1, first);
        Assert.Equal(0, queries.Count);
    }
}
