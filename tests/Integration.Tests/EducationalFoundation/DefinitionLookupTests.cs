using System.Net;
using System.Text.Json;
using Integration.Tests.SpecialEducation;

namespace Integration.Tests.EducationalFoundation;

/// <summary>Naming definitions of any type of a module by their ids, in one request and one query.</summary>
public sealed class DefinitionLookupTests(ApiFactory factory) : ObjectiveTestBase(factory)
{
    private const string Education = "/api/v1/education";

    [Fact]
    public async Task IdsOfAnyTypeOfTheCatalog_AreNamedAtOnce_AsTheLookupOfTheirTypeNamesThem()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await RatedItemAsync(layla, place, "ITEM");
        Guid motor = await CreateAsync(layla, Domains, Named("MOT"));
        Guid subject = await SubjectAsync("ARB");
        await SendAsync(layla, HttpMethod.Post, $"{Catalog}/disciplines/{place.Discipline}/deactivate", null, HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Post, $"{Domains}/{place.Domain}/deactivate", null, HttpStatusCode.OK);

        using HttpClient mohamed = await MohamedAsync();
        (string List, Guid Id)[] known =
            [(Domains, place.Domain), (Domains, motor), (SkillAreas, place.SkillArea), (SkillItems, item), ($"{Catalog}/disciplines", place.Discipline)];
        Dictionary<Guid, JsonElement> named = await NamedInOneQueryAsync(
            mohamed, $"{Catalog}/definitions/lookup", "CatalogDbContext", [.. known.Select(k => k.Id), item, Guid.NewGuid(), subject]);
        await AssertAsInTheirListsAsync(mohamed, known, named);

        // The state counts everything above, two levels up too.
        Assert.Equal([(true, false), (true, true), (false, false)], new[] { item, motor, place.Discipline }.Select(id => State(named[id])));
    }

    [Fact]
    public async Task EducationAnswersTheSame_AtItsOwnRoot()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid stage = await CreateAsync(ahmed, $"{Education}/stages", Named("EARLY"));
        Guid grade = await CreateAsync(ahmed, $"{Education}/grades", Named("G1", parentId: stage));
        Guid subject = await CreateAsync(ahmed, $"{Education}/subjects", Named("MATH"));
        Guid program = await CreateAsync(ahmed, $"{Education}/programs", Named("EIP"));
        await SendAsync(ahmed, HttpMethod.Post, $"{Education}/stages/{stage}/deactivate", null, HttpStatusCode.OK);

        (string List, Guid Id)[] known = [($"{Education}/grades", grade), ($"{Education}/subjects", subject), ($"{Education}/programs", program)];
        Dictionary<Guid, JsonElement> named = await NamedInOneQueryAsync(
            ahmed, $"{Education}/definitions/lookup", "EducationDbContext", [.. known.Select(k => k.Id), Guid.NewGuid()]);
        await AssertAsInTheirListsAsync(ahmed, known, named);

        // The stage was read to tell the state of its grade. It is named only when it is asked for.
        Assert.Equal((true, false), State(named[grade]));
        Assert.Equal((false, false), State(Assert.Single((await GetAsync(ahmed, $"{Education}/definitions/lookup?ids={stage}")).EnumerateArray())));
    }

    [Theory]
    [InlineData(Catalog)]
    [InlineData(Education)]
    public async Task AtMost100Ids_AreNamedAtOnce(string module)
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid[] ids = [.. Enumerable.Range(0, 100).Select(_ => Guid.NewGuid())];
        string url = $"{module}/definitions/lookup";

        Assert.Empty((await GetAsync(ahmed, $"{url}?ids={string.Join(',', ids)}")).EnumerateArray());
        Assert.Empty((await GetAsync(ahmed, $"{url}?ids={string.Join(',', ids)},{ids[0]}")).EnumerateArray());
        Assert.Empty((await GetAsync(ahmed, url)).EnumerateArray());

        JsonElement refused = await SendAsync(ahmed, HttpMethod.Get, $"{url}?ids={string.Join(',', ids)},{Guid.NewGuid()}", null, HttpStatusCode.BadRequest);
        Assert.Equal("validation.failed", refused.GetProperty("code").GetString());
        Assert.Equal("ids", Assert.Single(refused.GetProperty("errors").EnumerateArray()).GetProperty("field").GetString());
    }

    [Fact]
    public async Task WhoDoesNotReadTheLists_DoesNotReadTheNames()
    {
        using HttpClient guardian = await GuardianAsync();
        using HttpClient nobody = Factory.CreateClient();
        foreach (string module in new[] { Catalog, Education })
        {
            await SendAsync(guardian, HttpMethod.Get, $"{module}/definitions/lookup?ids={Guid.NewGuid()}", null, HttpStatusCode.Forbidden);
            await SendAsync(nobody, HttpMethod.Get, $"{module}/definitions/lookup?ids={Guid.NewGuid()}", null, HttpStatusCode.Unauthorized);
        }
    }

    private static async Task<Dictionary<Guid, JsonElement>> NamedInOneQueryAsync(HttpClient client, string url, string context, Guid[] ids)
    {
        using QueryCounter queries = new(context);
        JsonElement rows = await GetAsync(client, $"{url}?ids={string.Join(',', ids)}");
        Assert.Equal(1, queries.Count);
        return rows.EnumerateArray().ToDictionary(Id);
    }

    /// <summary>Exactly the known ones, each the same row as in the lookup of its own type.</summary>
    private static async Task AssertAsInTheirListsAsync(HttpClient client, (string List, Guid Id)[] known, Dictionary<Guid, JsonElement> named)
    {
        Assert.Equal(known.Select(k => k.Id).Order(), named.Keys.Order());
        foreach ((string list, Guid id) in known)
        {
            JsonElement own = Assert.Single((await GetAsync(client, $"{list}/lookup?ids={id}")).EnumerateArray());
            Assert.True(JsonElement.DeepEquals(own, named[id]), $"{own} is {named[id]}");
        }
    }

    private static (bool Active, bool Effectively) State(JsonElement row) =>
        (row.GetProperty("isActive").GetBoolean(), row.GetProperty("isEffectivelyActive").GetBoolean());
}
