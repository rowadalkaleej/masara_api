using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.EducationalFoundation;
using Integration.Tests.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>Migration <c>InterventionTypesBecomeServices</c> on a database that still has intervention types: each is
/// found in the services list, with its plan types.</summary>
public sealed class InterventionTypesUpgradeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Catalog = "/api/v1/catalog";
    private const string Old = "catalog.intervention_type";
    private const string BeforeTheServices = "20261224215254_StandardSet";

    [Fact]
    public async Task Upgrading_TurnsTheInterventionTypesIntoServices_AndTheSeedAddsOnlyTheNewOnes()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", "special_education_supervisor");
        using HttpClient layla = await SignInNewUserAsync("layla");
        Guid domain = await CreateAsync(layla, "domains", new { code = "DOM", nameAr = "مجال", nameEn = "Domain" });
        object planBody = new { code = "PLAN", nameAr = "خطة", nameEn = "Plan", attributes = new { role = "Component" } };
        Guid plan = await CreateAsync(ahmed, "plan-types", planBody);

        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        DbContext catalog = CatalogUpgrade.Context(services.ServiceProvider);
        Guid speech;
        Guid occupational;
        try
        {
            await CatalogUpgrade.DownToAsync(catalog, BeforeTheServices);

            speech = await AddAsync("SLT", """{"objectives": {"en": "Speaks"}, "deliveryMethod": "Group", "sessionMinutes": 30}""", $$"""{"domains": ["{{domain}}"]}""");
            occupational = await AddAsync("OT", """{"deliveryMethod": "Individual"}""", "{}");
            await LinkAsync(speech, Old, "domains", domain, "catalog.domain");
            await LinkAsync(plan, "catalog.plan_type", "interventions", speech, Old);
            await Factory.ExecuteAsync("""
                update catalog.definitions set "Links" = jsonb_build_object('interventions', jsonb_build_array(@t::text)) where "Id" = @s
                """, ("s", plan), ("t", speech));

            // Seeded before, and PT deleted by an administrator since.
            await Factory.ExecuteAsync("""
                insert into catalog.definition_seed_markers ("Type", "Code", "SeededAt")
                select 'catalog.intervention_type', code, now() from unnest(array['SLT', 'OT', 'PT']) code
                """);
        }
        finally
        {
            await catalog.Database.MigrateAsync();
        }

        await StarterSeedTests.SeedStarterAsync(Factory);

        JsonElement[] all = [.. (await GetAsync(layla, "services?pageSize=100")).GetProperty("items").EnumerateArray()];
        Assert.Equal(14, all.Length);
        Assert.DoesNotContain(all, s => s.GetProperty("code").GetString() == "PT");
        AssertService(all.Single(s => Id(s) == speech), "SLT", "Group", 30);
        AssertService(all.Single(s => Id(s) == occupational), "OT", "Individual", 45);

        // The plan type keeps its service, and both are still edited.
        Assert.Equal(speech, Id(Assert.Single((await GetAsync(ahmed, $"plan-types/{plan}")).GetProperty("links").GetProperty("interventions").EnumerateArray())));
        Assert.Contains(plan, (await GetAsync(layla, $"services/{speech}")).GetProperty("links").GetProperty("planTypes").EnumerateArray().Select(Id));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Catalog}/plan-types/{plan}",
            new { nameAr = "خطة", nameEn = "Renamed", attributes = new { role = "Component" }, links = new { interventions = new[] { speech, occupational } } }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(layla, HttpMethod.Put, $"{Catalog}/services/{speech}",
            new { nameAr = "خدمة", nameEn = "Renamed", attributes = new { mode = "Both", sessionMinutes = 45, sessionsPerWeek = 1 } }, HttpStatusCode.OK);

        // What a service does not have is gone from the other side too.
        Assert.Empty((await GetAsync(layla, $"domains/{domain}/usage")).EnumerateArray());
    }

    [Fact]
    public async Task Upgrading_KeepsTheTextOfTheObjectives_InTheDescriptionOfItsLanguage()
    {
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        DbContext catalog = CatalogUpgrade.Context(services.ServiceProvider);
        string filled = new('d', 1990);
        try
        {
            await CatalogUpgrade.DownToAsync(catalog, BeforeTheServices);
            await AddAsync("EMPTY", """{"objectives": {"ar": " ينطق الأصوات ", "en": "Speaks"}}""", "{}", descriptionEn: " ");
            await AddAsync("FILLED", """{"objectives": {"ar": "ينطق الأصوات", "en": "Speaks"}}""", "{}", "جلسات النطق", "Speech sessions");
            await AddAsync("ONE", """{"objectives": {"en": "Speaks", "ar": ""}}""", "{}", "جلسات النطق", "Speech sessions");
            await AddAsync("LONG", """{"objectives": {"en": "Speaks clearly"}}""", "{}", descriptionEn: filled);
            await AddAsync("NONE", """{"deliveryMethod": "Group"}""", "{}", null, "Speech sessions");
        }
        finally
        {
            await catalog.Database.MigrateAsync();
        }

        Assert.Equal(
        [
            "EMPTY: ينطق الأصوات | Speaks",
            "FILLED: جلسات النطق||ينطق الأصوات | Speech sessions||Speaks",
            $"LONG: - | {filled}||Speaks c",
            "NONE: - | Speech sessions",
            "ONE: جلسات النطق | Speech sessions||Speaks",
        ], await Factory.ScalarAsync<string[]>("""
            select array_agg("Code" || ': ' || replace(coalesce("DescriptionAr", '-') || ' | ' || coalesce("DescriptionEn", '-'), E'\n', '|') order by "Code" collate "C")
            from catalog.definitions where "Type" = 'catalog.service'
            """));
    }

    [Fact]
    public async Task GoingBack_IsRefused_WithTheReason_InsteadOfDoingNothing()
    {
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        DbContext catalog = CatalogUpgrade.Context(services.ServiceProvider);
        try
        {
            NotSupportedException refused = await Assert.ThrowsAsync<NotSupportedException>(() => catalog.GetService<IMigrator>().MigrateAsync(BeforeTheServices));
            Assert.Contains("cannot be undone", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            await catalog.Database.MigrateAsync();
        }
    }

    private static void AssertService(JsonElement service, string code, string mode, int sessionMinutes)
    {
        Assert.Equal(code, service.GetProperty("code").GetString());
        JsonElement attributes = service.GetProperty("attributes");
        Assert.Equal(["mode", "sessionMinutes", "sessionsPerWeek"], attributes.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(mode, attributes.GetProperty("mode").GetString());
        Assert.Equal(sessionMinutes, attributes.GetProperty("sessionMinutes").GetInt32());
        Assert.Equal(2, attributes.GetProperty("sessionsPerWeek").GetInt32());
    }

    /// <summary>An intervention type as the old seed left it.</summary>
    private async Task<Guid> AddAsync(string code, string attributes, string links, string? descriptionAr = null, string? descriptionEn = null)
    {
        var id = Guid.CreateVersion7();
        await Factory.ExecuteAsync("""
            insert into catalog.definitions
                ("Id", "Type", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "Attributes", "Links", "Revision", "CreatedAt")
            values (@id, 'catalog.intervention_type', @code, @code, @code, nullif(@ar, ''), nullif(@en, ''), 1, 0, @attributes::jsonb, @links::jsonb, 1, now())
            """, ("id", id), ("code", code), ("attributes", attributes), ("links", links), ("ar", descriptionAr ?? string.Empty), ("en", descriptionEn ?? string.Empty));
        return id;
    }

    private Task LinkAsync(Guid source, string sourceType, string name, Guid target, string targetType) => Factory.ExecuteAsync("""
        insert into catalog.definition_links ("SourceId", "SourceType", "Name", "TargetId", "TargetType") values (@s, @st, @n, @t, @tt)
        """, ("s", source), ("st", sourceType), ("n", name), ("t", target), ("tt", targetType));

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static async Task<Guid> CreateAsync(HttpClient client, string segment, object body) =>
        Id(await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Catalog}/{segment}", body, HttpStatusCode.Created));

    private static Task<JsonElement> GetAsync(HttpClient client, string path) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Catalog}/{path}", null, HttpStatusCode.OK);
}
