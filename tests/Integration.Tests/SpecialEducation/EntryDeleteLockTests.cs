using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// An entry is deleted at the moment another request saves something that uses it. Whichever is first, the other waits for
/// it: nothing is left with an entry that is gone. The test holds the transaction of the first one open, so that the second
/// always meets it.
/// </summary>
public sealed class EntryDeleteLockTests(ApiFactory factory) : ChecklistTestBase(factory)
{
    private const string Disciplines = $"{Catalog}/disciplines";
    private const string Tools = $"{Catalog}/tools";
    private const string Services = $"{Catalog}/services";
    private const string PlanTypes = $"{Catalog}/plan-types";

    [Theory]
    [InlineData("""
        select 1 from catalog.definitions where "Id" = @entry for key share;
        insert into catalog.definition_links ("SourceId", "SourceType", "Name", "TargetId", "TargetType")
        values (gen_random_uuid(), 'catalog.medical_category', 'disciplines', @entry, 'catalog.discipline')
        """)]
    [InlineData("""insert into catalog.standard_set_entries ("DefinitionId", "AddedAt") values (@entry, now())""")]
    public async Task ADelete_WaitsForTheSaveThatUsesTheEntry_AndIsThenRefused(string save)
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await CreateAsync(layla, Disciplines, Named("SPEECH"));

        HttpResponseMessage deleted = await SendDuringAsync(save, discipline, () => layla.DeleteAsync(TestApi.Url($"{Disciplines}/{discipline}")));

        Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
        Assert.Equal("catalog.disciplines.in_use", await deleted.CodeAsync());
        await GetAsync(layla, $"{Disciplines}/{discipline}");
    }

    [Fact]
    public async Task ASaveThatNamesAnEntry_WaitsForItsDelete_AndDoesNotFindIt()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Place place = await PlaceAsync(layla);

        // In a link, in an attribute, and inside the mastery criteria of a skill.
        Guid strategy = await CreateAsync(ahmed, Strategies, Named("PLAY"));
        await AssertNotFoundAsync(strategy, "links.strategies", () => PostRawAsync(ahmed, PlanTypes,
            Named("PLAN", attributes: new { role = "Component" }, links: new { strategies = new[] { strategy } })));
        Guid discipline = await CreateAsync(layla, Disciplines, Named("SPEECH"));
        await AssertNotFoundAsync(discipline, "attributes.discipline", () => PostRawAsync(layla, Tools, Named("TEST", attributes: new { discipline })));
        Guid method = await CreateAsync(ahmed, $"{Catalog}/measurement-methods", Named("PERCENT", attributes: new { kind = "Percentage" }));
        Guid category = await CreateAsync(layla, $"{Catalog}/skill-categories", Named("CATEGORY", parentId: place.Domain));
        await AssertNotFoundAsync(method, "attributes.mastery.methodId", () => PostRawAsync(layla, $"{Catalog}/skills", Named("SKILL", parentId: category, attributes: new
        {
            observableBehavior = Text("Asks for help"),
            mastery = new { text = Text("Most of the time"), methodId = method },
        })));

        // Picked for a checklist.
        Guid item = await RatedItemAsync(layla, place, "ITEM");
        await AssertNotFoundAsync(item, "items[0].id", () => PostRawAsync(layla, Checklists,
            Checklist(place, Item(place, "Points") with { Id = item, Type = "Rating" })));

        // Selected by a branch.
        Guid service = await ServiceAsync(layla);
        HttpResponseMessage selected = await SendDuringDeleteAsync(service, () =>
            sara.PutAsJsonAsync(TestApi.Url($"{Catalog}/branches/{Riyadh}/services"), new { kind = "Service", definitionId = service }));
        Assert.Equal((HttpStatusCode.BadRequest, "catalog.branch_services.definition_invalid"), (selected.StatusCode, await selected.CodeAsync()));
    }

    [Fact]
    public async Task AnEditOfTheEntryItself_WaitsForItsDelete_AndDoesNotFindIt()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient ahmed = await AhmedAsync();
        Guid plan = await CreateAsync(ahmed, PlanTypes, Named("PLAN", attributes: new { role = "Component" }));
        Guid service = await ServiceAsync(layla);

        // Only the plan types it is listed by change, and those are kept with the plan types.
        HttpResponseMessage edited = await SendDuringDeleteAsync(service, () => layla.PutAsJsonAsync(TestApi.Url($"{Services}/{service}"),
            Named("SPEECH", attributes: new { mode = "Both" }, links: new { planTypes = new[] { plan } })));

        Assert.Equal(HttpStatusCode.NotFound, edited.StatusCode);
        Assert.Empty((await GetAsync(ahmed, $"{PlanTypes}/{plan}")).GetProperty("links").GetProperty("interventions").EnumerateArray());
    }

    [Fact]
    public async Task AGoalGivenAgain_WaitsForTheDeleteOfItsOldObjective_AndGetsANewOne()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem points = Item(place, "Points") with { Goal = Text("Understands") };
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Checklist(place, points), HttpStatusCode.Created);
        Guid checklist = Id(created);
        JsonElement item = Assert.Single(ItemsOf(created));
        Guid objective = item.GetProperty("objectiveId").GetGuid();
        points = points with { Id = Id(item) };

        // The objective is as the save would leave it, so the save has nothing to write on it.
        await SaveAsync(layla, checklist, place, points with { Goal = null });
        await SendAsync(layla, HttpMethod.Post, $"{Objectives}/{objective}/activate", null, HttpStatusCode.OK);

        HttpResponseMessage saved = await SendDuringDeleteAsync(objective, () =>
            layla.PutAsJsonAsync(TestApi.Url($"{Checklists}/{checklist}"), Checklist(place, points)));

        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        JsonElement read = Assert.Single(ItemsOf(await GetAsync(layla, $"{Checklists}/{checklist}")));
        Assert.NotEqual(objective, read.GetProperty("objectiveId").GetGuid());
        Assert.Equal(Id(await OnlyObjectiveAsync(layla, item)), read.GetProperty("objectiveId").GetGuid());
    }

    private static Task<Guid> ServiceAsync(HttpClient layla) => CreateAsync(layla, Services, Named("SPEECH", attributes: new { mode = "Both" }));

    /// <summary>The save answers what it answers for any id that is not there, on the field that names the entry.</summary>
    private async Task AssertNotFoundAsync(Guid entry, string field, Func<Task<HttpResponseMessage>> save)
    {
        HttpResponseMessage response = await SendDuringDeleteAsync(entry, save);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, text);
        JsonElement error = Assert.Single(JsonElement.Parse(text).GetProperty("errors").EnumerateArray());
        Assert.Equal((field, "validation.reference_not_found"), (error.GetProperty("field").GetString(), error.GetProperty("code").GetString()));
    }

    private Task<HttpResponseMessage> SendDuringDeleteAsync(Guid entry, Func<Task<HttpResponseMessage>> send) =>
        SendDuringAsync("""delete from catalog.definitions where "Id" = @entry""", entry, send);

    /// <summary>Sends the request while the transaction that ran <paramref name="sql"/> is still open, and commits that one only
    /// when the request waits for it.</summary>
    private async Task<HttpResponseMessage> SendDuringAsync(string sql, Guid entry, Func<Task<HttpResponseMessage>> send)
    {
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlTransaction first = await connection.BeginTransactionAsync();
        await using NpgsqlCommand command = new(sql, connection, first);
        command.Parameters.AddWithValue("entry", entry);
        await command.ExecuteNonQueryAsync();

        Task<HttpResponseMessage> second = send();
        while (await Factory.ScalarAsync<long>("select count(*) from pg_stat_activity where @first = any(pg_blocking_pids(pid))", ("first", connection.ProcessID)) == 0)
        {
            Assert.False(second.IsCompleted, "The request did not wait for the other one.");
            await Task.Delay(20);
        }

        await first.CommitAsync();
        return await second;
    }
}
