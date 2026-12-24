using System.Net;
using System.Text.Json;
using BuildingBlocks;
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
        DbContext catalog = services.ServiceProvider.GetServices<ModuleDbContextType>()
            .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
            .Single(c => c.Model.GetDefaultSchema() == "catalog");
        Guid speech;
        Guid occupational;
        try
        {
            await catalog.GetService<IMigrator>().MigrateAsync("20261224215254_StandardSet");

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
    private async Task<Guid> AddAsync(string code, string attributes, string links)
    {
        var id = Guid.CreateVersion7();
        await Factory.ExecuteAsync("""
            insert into catalog.definitions
                ("Id", "Type", "Code", "NameAr", "NameEn", "Sequence", "Status", "Attributes", "Links", "Revision", "CreatedAt")
            values (@id, 'catalog.intervention_type', @code, @code, @code, 1, 0, @attributes::jsonb, @links::jsonb, 1, now())
            """, ("id", id), ("code", code), ("attributes", attributes), ("links", links));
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
