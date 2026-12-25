using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.EducationalFoundation;
using Integration.Tests.Students;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// What an IEP and a diagnosis section are filled from: services, accommodations and tools, and their links to a medical
/// category or diagnosis. Layla is the Head Supervisor (the catalog maintainer), Huda is a Supervisor in Riyadh, Mohamed
/// is a specialist (a care team member).
/// </summary>
public sealed class ServiceCatalogTests(ApiFactory factory) : MedicalLinkTestBase(factory)
{
    private const string Services = $"{Catalog}/services";
    private const string Accommodations = $"{Catalog}/accommodations";
    private const string Tools = $"{Catalog}/tools";
    private const string StandardSet = $"{Catalog}/standard-set";

    [Theory]
    [InlineData("Individual")]
    [InlineData("Group")]
    [InlineData("Both")]
    public async Task AHeadSupervisor_AddsAndEditsAService_AndReadsBackItsNameModeAndDefaults(string mode)
    {
        using HttpClient layla = await LaylaAsync();

        Guid id = Id(await SendAsync(layla, HttpMethod.Post, Services, Service("SPEECH", mode, 30, 3), HttpStatusCode.Created));
        AssertService(await GetAsync(layla, $"{Services}/{id}"), "Entry SPEECH", mode, 30, 3);

        await SendAsync(layla, HttpMethod.Put, $"{Services}/{id}", Service("SPEECH", mode, 45, 1, "Renamed"), HttpStatusCode.OK);
        AssertService(await GetAsync(layla, $"{Services}/{id}"), "Renamed SPEECH", mode, 45, 1);
        AssertService(Assert.Single(await ItemsAsync(layla, $"{Services}?search=renamed&mode={mode}")), "Renamed SPEECH", mode, 45, 1);
    }

    [Fact]
    public async Task AService_OfAnyOtherMode_OrWithADefaultOutOfRange_IsRefused()
    {
        using HttpClient layla = await LaylaAsync();

        await AssertInvalidAsync(layla, Services, Entry("S1", new { mode = "Remote", sessionMinutes = 45, sessionsPerWeek = 2 }), "attributes.mode");
        await AssertInvalidAsync(layla, Services, Entry("S1", new { sessionMinutes = 45, sessionsPerWeek = 2 }), "attributes.mode");
        await AssertInvalidAsync(layla, Services, Entry("S1", new { mode = "Both", sessionMinutes = 0, sessionsPerWeek = 2 }), "attributes.sessionMinutes");
        await AssertInvalidAsync(layla, Services, Entry("S1", new { mode = "Both", sessionMinutes = 45, sessionsPerWeek = 0 }), "attributes.sessionsPerWeek");
        Assert.Empty(await ItemsAsync(layla, Services));
    }

    [Fact]
    public async Task AService_WithOnlyOneOfTheTwoSessionDefaults_IsRefused_NamingTheMissingOne()
    {
        using HttpClient layla = await LaylaAsync();

        await AssertInvalidAsync(layla, Services, Entry("S1", new { mode = "Both", sessionMinutes = 45 }), "attributes.sessionsPerWeek");
        await AssertInvalidAsync(layla, Services, Entry("S1", new { mode = "Both", sessionsPerWeek = 2 }), "attributes.sessionMinutes");
        Assert.Empty(await ItemsAsync(layla, Services));
    }

    [Fact]
    public async Task AService_IsNotLeftWithOneSessionDefault_ByAnEdit()
    {
        using HttpClient layla = await LaylaAsync();
        Guid id = await CreateAsync(layla, Services, Service("SPEECH"));

        JsonElement refused = await SendAsync(layla, HttpMethod.Put, $"{Services}/{id}", Entry("SPEECH", new { mode = "Both", sessionMinutes = 30 }), HttpStatusCode.BadRequest);
        JsonElement error = Assert.Single(refused.GetProperty("errors").EnumerateArray());
        Assert.Equal(("attributes.sessionsPerWeek", "validation.required"), (error.GetProperty("field").GetString(), error.GetProperty("code").GetString()));
        AssertService(await GetAsync(layla, $"{Services}/{id}"), "Entry SPEECH", "Both", 45, 2);
    }

    [Fact]
    public async Task ASupportServiceGivenWithoutSessions_IsSaved_AndHasNoDefaults()
    {
        using HttpClient layla = await LaylaAsync();

        Guid id = await CreateAsync(layla, Services, Entry("TRANSPORT", new { mode = "Individual" }));
        Assert.Equal(["mode"], AttributeNames(await GetAsync(layla, $"{Services}/{id}")));

        // One that had sessions stops having them.
        Guid speech = await CreateAsync(layla, Services, Service("SPEECH"));
        await SendAsync(layla, HttpMethod.Put, $"{Services}/{speech}", Entry("SPEECH", new { mode = "Both" }), HttpStatusCode.OK);
        Assert.Equal(["mode"], AttributeNames(await GetAsync(layla, $"{Services}/{speech}")));
    }

    [Fact]
    public async Task AServiceForAGroup_StoresOnlyThatFact()
    {
        using HttpClient layla = await LaylaAsync();

        foreach (string field in new[] { "members", "students", "goals", "groupGoals" })
        {
            JsonObject attributes = new() { ["mode"] = "Group", ["sessionMinutes"] = 45, ["sessionsPerWeek"] = 2, [field] = new JsonArray("one") };
            await AssertInvalidAsync(layla, Services, Entry("GROUP", attributes), $"attributes.{field}");
        }

        Guid id = Id(await SendAsync(layla, HttpMethod.Post, Services, Service("GROUP", "Group"), HttpStatusCode.Created));
        JsonElement saved = await GetAsync(layla, $"{Services}/{id}");
        Assert.Equal(["mode", "sessionMinutes", "sessionsPerWeek"], AttributeNames(saved));
        Assert.Equal(["ageRanges", "assistiveTools", "planTypes"], saved.GetProperty("links").EnumerateObject().Select(l => l.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ThereIsNoInterventionTypesList_ToReadOrEdit()
    {
        using HttpClient layla = await LaylaAsync();
        const string old = $"{Catalog}/intervention-types";

        await SendAsync(layla, HttpMethod.Get, old, null, HttpStatusCode.NotFound);
        await SendAsync(layla, HttpMethod.Get, $"{old}/lookup", null, HttpStatusCode.NotFound);
        await SendAsync(layla, HttpMethod.Post, old, Service("SPEECH"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AnAccommodation_IsOfOneOfTheSixTypes()
    {
        using HttpClient layla = await LaylaAsync();
        string[] types = ["Curriculum", "TeachingMethod", "ClassroomEnvironment", "Homework", "Tests", "AssistiveTechnology"];

        foreach (string type in types)
        {
            Guid id = Id(await SendAsync(layla, HttpMethod.Post, Accommodations, Entry(type, new { type }), HttpStatusCode.Created));
            Assert.Equal(type, (await GetAsync(layla, $"{Accommodations}/{id}")).GetProperty("attributes").GetProperty("type").GetString());
            Assert.Equal(id, Id(Assert.Single(await ItemsAsync(layla, $"{Accommodations}?type={type}"))));
        }

        await AssertInvalidAsync(layla, Accommodations, Entry("OTHER", new { type = "Transport" }), "attributes.type");
        await AssertInvalidAsync(layla, Accommodations, Entry("OTHER", new { type = "" }), "attributes.type");
        await AssertInvalidAsync(layla, Accommodations, Entry("OTHER"), "attributes.type");
        Assert.Equal(types.Length, (await ItemsAsync(layla, Accommodations)).Length);
    }

    [Fact]
    public async Task AHeadSupervisor_EditsAnAccommodation_AndItsType()
    {
        using HttpClient layla = await LaylaAsync();
        Guid id = Id(await SendAsync(layla, HttpMethod.Post, Accommodations, Entry("TIME", new { type = "Tests" }), HttpStatusCode.Created));

        await SendAsync(layla, HttpMethod.Put, $"{Accommodations}/{id}", Entry("TIME", new { type = "Homework" }, "Renamed"), HttpStatusCode.OK);

        JsonElement found = Assert.Single(await ItemsAsync(layla, $"{Accommodations}?search=renamed"));
        Assert.Equal("Homework", found.GetProperty("attributes").GetProperty("type").GetString());
        await SendAsync(layla, HttpMethod.Put, $"{Accommodations}/{id}", Entry("TIME", null, "Renamed"), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ATool_NamesItsDiscipline_AndTheToolsOfOneDisciplineAreRead()
    {
        using HttpClient layla = await LaylaAsync();
        Guid speech = await CreateAsync(layla, Disciplines, Entry("SPEECH"));
        Guid motor = await CreateAsync(layla, Disciplines, Entry("MOTOR"));
        Guid tool = await CreateAsync(layla, Tools, Entry("TEST-A", new { discipline = speech }));
        await CreateAsync(layla, Tools, Entry("TEST-B", new { discipline = motor }));

        using HttpClient mohamed = await MohamedAsync();
        JsonElement ofSpeech = Assert.Single(await ItemsAsync(mohamed, $"{Tools}?status=active&discipline={speech}"));
        Assert.Equal(tool, Id(ofSpeech));
        JsonElement read = await GetAsync(mohamed, $"{Tools}/{tool}");
        Assert.Equal("SPEECH", Assert.Single(read.GetProperty("references").GetProperty("discipline").EnumerateArray()).GetProperty("code").GetString());

        // Edited: another name and another discipline.
        await SendAsync(layla, HttpMethod.Put, $"{Tools}/{tool}", Entry("TEST-A", new { discipline = motor }, "Renamed"), HttpStatusCode.OK);
        Assert.Empty(await ItemsAsync(mohamed, $"{Tools}?discipline={speech}"));
        Assert.Equal(2, (await ItemsAsync(mohamed, $"{Tools}?discipline={motor}")).Length);
        Assert.Equal(tool, Id(Assert.Single(await ItemsAsync(mohamed, $"{Tools}?search=renamed"))));

        await AssertInvalidAsync(layla, Tools, Entry("TEST-C"), "attributes.discipline");
        await AssertInvalidAsync(layla, Tools, Entry("TEST-C", new { discipline = tool }), "attributes.discipline");
    }

    [Fact]
    public async Task ATool_IsNoSkillItem_AndHasNone()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await CreateAsync(layla, Disciplines, Entry("SPEECH"));
        Guid tool = await CreateAsync(layla, Tools, Entry("TEST", new { discipline }));
        Guid domain = await CreateAsync(layla, $"{Catalog}/domains", Entry("DOM"));
        Guid area = await CreateAsync(layla, $"{Catalog}/skill-areas", Entry("AREA", parentId: domain));
        object rated = new { type = "Rating", discipline };
        Guid item = await CreateAsync(layla, $"{Catalog}/skill-items", Entry("ITEM", rated, parentId: area));

        // It is in the list of tools and nowhere among the skill items, which are what a checklist is made of.
        await SendAsync(layla, HttpMethod.Get, $"{Catalog}/skill-items/{tool}", null, HttpStatusCode.NotFound);
        Assert.Equal(item, Id(Assert.Single(await ItemsAsync(layla, $"{Catalog}/skill-items"))));
        Assert.Equal(tool, Id(Assert.Single(await ItemsAsync(layla, Tools))));

        // No skill item under a tool, and none linked or listed on it.
        await AssertInvalidAsync(layla, $"{Catalog}/skill-items", Entry("ITEM-2", rated, parentId: tool), "parentId");
        await AssertInvalidAsync(layla, Tools, Entry("TEST-2", new { discipline }, parentId: area), "parentId");
        await AssertInvalidAsync(layla, Tools, Entry("TEST-2", new { discipline }, links: new { skillItems = new[] { item } }), "links.skillItems");
        await AssertInvalidAsync(layla, Tools, Entry("TEST-2", new { discipline, skillItems = new[] { item } }), "attributes.skillItems");
        JsonElement saved = await GetAsync(layla, $"{Tools}/{tool}");
        Assert.Equal(["discipline"], AttributeNames(saved));
        Assert.Empty(saved.GetProperty("links").EnumerateObject());
    }

    [Fact]
    public async Task EveryoneElse_ReadsTheThreeLists_AndChangesNothing_AndAGuardianDoesNotEvenRead()
    {
        using HttpClient layla = await LaylaAsync();
        (string List, Guid Id, object Body)[] entries = await OneOfEachAsync(layla);
        HttpClient[] readers = await ReadersAsync();
        using HttpClient guardian = await GuardianAsync();

        foreach ((string list, Guid id, object body) in entries)
        {
            foreach (HttpClient client in readers.Append(guardian))
            {
                HttpStatusCode read = client == guardian ? HttpStatusCode.Forbidden : HttpStatusCode.OK;
                foreach (string url in new[] { list, $"{list}/lookup", $"{list}/{id}" })
                {
                    await SendAsync(client, HttpMethod.Get, url, null, read);
                }

                await SendAsync(client, HttpMethod.Post, list, body, HttpStatusCode.Forbidden);
                await SendAsync(client, HttpMethod.Put, $"{list}/{id}", body, HttpStatusCode.Forbidden);
            }

            Assert.Equal(id, Id(Assert.Single(await ItemsAsync(layla, list))));
        }
    }

    [Fact]
    public async Task AnEntryMadeByHand_IsUsableAsSoonAsItIsSaved()
    {
        using HttpClient layla = await LaylaAsync();
        (string List, Guid Id, object Body)[] entries = await OneOfEachAsync(layla);
        using HttpClient mohamed = await MohamedAsync();

        foreach ((string list, Guid id, _) in entries)
        {
            JsonElement offered = Assert.Single((await GetAsync(mohamed, $"{list}/lookup")).EnumerateArray());
            Assert.Equal(id, Id(offered));
            Assert.True(offered.GetProperty("isEffectivelyActive").GetBoolean());
        }
    }

    [Fact]
    public async Task AHeadSupervisor_LinksACategoryAndADiagnosis_ToAServiceAnAccommodationAndATool_AndRemovesTheLink()
    {
        using HttpClient layla = await LaylaAsync();
        (string List, Guid Id, object Body)[] entries = await OneOfEachAsync(layla);
        Guid category = await CreateAsync(layla, Categories, Entry("CAT"));
        Guid diagnosis = await CreateAsync(layla, Diagnoses, Entry("DX", parentId: category));
        using HttpClient mohamed = await MohamedAsync();
        string[] names = ["services", "accommodations", "tools"];

        foreach ((string url, Guid? parentId) in new[] { ($"{Categories}/{category}", (Guid?)null), ($"{Diagnoses}/{diagnosis}", category) })
        {
            object Linking(string name, params Guid[] targets) => Entry(parentId is null ? "CAT" : "DX", parentId: parentId, links: new Dictionary<string, Guid[]> { [name] = targets });
            foreach ((string name, Guid target) in names.Zip(entries.Select(e => e.Id)))
            {
                Assert.Empty(Linked(await GetAsync(layla, url), name));
                await SendAsync(mohamed, HttpMethod.Put, url, Linking(name, target), HttpStatusCode.Forbidden);
                await SendAsync(layla, HttpMethod.Put, url, Linking(name, target), HttpStatusCode.OK);
                Assert.Equal([target], Linked(await GetAsync(mohamed, url), name));
            }

            // Each link is of its own kind.
            HttpResponseMessage wrong = await layla.PutAsJsonAsync(TestApi.Url(url), Linking("services", entries[1].Id));
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            Assert.Contains("\"links.services\"", await wrong.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            // Removing one leaves the others, and the entry itself, in place.
            foreach (((string name, (string List, Guid Id, object Body) entry), int removed) in names.Zip(entries).Select((pair, i) => (pair, i + 1)))
            {
                await SendAsync(layla, HttpMethod.Put, url, Linking(name), HttpStatusCode.OK);
                JsonElement read = await GetAsync(layla, url);
                Assert.Empty(Linked(read, name));
                Assert.Equal(names.Length - removed, names.Count(n => Linked(read, n).Length == 1));
                await GetAsync(layla, $"{entry.List}/{entry.Id}");
            }
        }
    }

    [Fact]
    public async Task ALink_OnlyOffersTheEntry_AndChangesNoStudentRecord()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        (string List, Guid Id, object Body)[] entries = await OneOfEachAsync(layla);
        Guid category = await CreateAsync(layla, Categories, Entry("CAT"));
        Guid student = Id(await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000062"));
        const string messages = "select count(*) from shared.outbox_messages";
        long queued = await Factory.ScalarAsync<long>(messages);
        string file = (await GetAsync(ahmed, $"/api/v1/students/{student}")).GetRawText();

        object links = new { services = new[] { entries[0].Id }, accommodations = new[] { entries[1].Id }, tools = new[] { entries[2].Id } };
        await SendAsync(layla, HttpMethod.Put, $"{Categories}/{category}", Entry("CAT", links: links), HttpStatusCode.OK);

        // The student's file is the same, and no other module was told anything.
        Assert.Equal(file, (await GetAsync(ahmed, $"/api/v1/students/{student}")).GetRawText());
        Assert.Equal(queued, await Factory.ScalarAsync<long>(messages));
    }

    [Fact]
    public async Task AHeadSupervisor_MarksAServiceAnAccommodationAndATool_AsStandard_AndEachIsUnderItsKind()
    {
        using HttpClient layla = await LaylaAsync();
        (string List, Guid Id, object Body)[] entries = await OneOfEachAsync(layla);
        using HttpClient mohamed = await MohamedAsync();

        foreach ((string list, Guid id, _) in entries)
        {
            Assert.Empty(await StandardAsync(mohamed, list));
            await SendAsync(mohamed, HttpMethod.Put, $"{StandardSet}/{id}", null, HttpStatusCode.Forbidden);
            await SendAsync(layla, HttpMethod.Put, $"{StandardSet}/{id}", null, HttpStatusCode.NoContent);
        }

        foreach ((string list, Guid id, _) in entries)
        {
            Assert.Equal([id], await StandardAsync(mohamed, list));
            await SendAsync(layla, HttpMethod.Delete, $"{StandardSet}/{id}", null, HttpStatusCode.NoContent);
            Assert.Empty(await StandardAsync(mohamed, list));
        }
    }

    [Fact]
    public async Task TheSeed_HasTheInterventionTypesAmongTheServices_TheAccommodationsAndTheTools_AllNotReviewedAndUsable()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        JsonElement[] services = await ItemsAsync(layla, Services);
        string[] interventionTypes = ["SLT", "OT", "PT", "BEH", "ACR", "SST", "DLS", "SNS", "VOT", "FCT"];
        string[] others = ["RR", "PSYS", "SOCS", "TECH", "MED"];
        Assert.Equal(interventionTypes.Concat(others).Order(StringComparer.Ordinal), Codes(services));
        Assert.All(services, s => Assert.Equal(["mode", "sessionMinutes", "sessionsPerWeek"], AttributeNames(s)));

        JsonElement[] accommodations = await ItemsAsync(layla, Accommodations);
        Assert.Equal(["AssistiveTechnology", "ClassroomEnvironment", "Curriculum", "Homework", "TeachingMethod", "Tests"],
            accommodations.Select(a => a.GetProperty("attributes").GetProperty("type").GetString()).Distinct().Order(StringComparer.Ordinal));

        JsonElement[] tools = await ItemsAsync(layla, Tools);
        Assert.Equal(35, tools.Length);
        Guid[] disciplines = [.. (await ItemsAsync(layla, Disciplines)).Select(Id)];
        Assert.All(tools, t => Assert.Contains(t.GetProperty("attributes").GetProperty("discipline").GetGuid(), disciplines));

        foreach (JsonElement[] seeded in new[] { services, accommodations, tools })
        {
            Assert.All(seeded, e => Assert.False(e.GetProperty("isReviewed").GetBoolean()));
            Assert.All(seeded, e => Assert.True(e.GetProperty("isEffectivelyActive").GetBoolean()));
            foreach (string name in new[] { "nameAr", "nameEn" })
            {
                Assert.Equal(seeded.Length, seeded.Select(e => e.GetProperty(name).GetString()).Distinct().Count());
            }
        }

        // The plan types keep their services.
        JsonElement plan = (await ItemsAsync(layla, $"{Catalog}/plan-types?search=SLP")).Single();
        Assert.Equal(["SLT"], Codes((await GetAsync(layla, $"{Catalog}/plan-types/{Id(plan)}")).GetProperty("links").GetProperty("interventions").EnumerateArray()));

        // Not reviewed, and yet linked, put in the standard set and edited; seeding again brings nothing back or twice.
        JsonElement speech = services.Single(s => s.GetProperty("code").GetString() == "SLT");
        Guid category = await CreateAsync(layla, Categories, Entry("CAT", links: new { services = new[] { Id(speech) } }));
        Assert.Equal([Id(speech)], Linked(await GetAsync(layla, $"{Categories}/{category}"), "services"));
        await SendAsync(layla, HttpMethod.Put, $"{StandardSet}/{Id(speech)}", null, HttpStatusCode.NoContent);
        await SendAsync(layla, HttpMethod.Put, $"{Services}/{Id(speech)}", Service("SLT", "Individual", 30, 3, "Edited"), HttpStatusCode.OK);
        await StarterSeedTests.SeedStarterAsync(Factory);
        Assert.Equal(services.Length, (await ItemsAsync(layla, Services)).Length);
        AssertService(await GetAsync(layla, $"{Services}/{Id(speech)}"), "Edited SLT", "Individual", 30, 3);
    }

    [Fact]
    public async Task ABranchManager_SaysWhichServicesTheBranchOffers()
    {
        using HttpClient layla = await LaylaAsync();
        Guid service = await CreateAsync(layla, Services, Service("SPEECH"));
        using HttpClient sara = await SaraAsync();
        string url = $"{Catalog}/branches/{Riyadh}/services";

        await SendAsync(sara, HttpMethod.Put, url, new { kind = "Service", definitionId = service }, HttpStatusCode.OK);

        JsonElement offered = Assert.Single((await GetAsync(sara, $"{url}?kind=Service")).EnumerateArray());
        Assert.Equal("Service", offered.GetProperty("kind").GetString());
        Assert.Equal(service, offered.GetProperty("definitionId").GetGuid());
        await SendAsync(sara, HttpMethod.Get, $"{url}?kind=InterventionType", null, HttpStatusCode.BadRequest);
    }

    /// <summary>The ids of one link set of a category or diagnosis.</summary>
    private static Guid[] Linked(JsonElement entry, string name) => [.. entry.GetProperty("links").GetProperty(name).EnumerateArray().Select(Id)];

    /// <summary>What the standard set page shows under the entry kind of <paramref name="list"/>.</summary>
    private static async Task<Guid[]> StandardAsync(HttpClient client, string list) =>
        [.. (await GetAsync(client, StandardSet)).GetProperty("kinds").EnumerateArray()
            .Single(k => $"{Catalog}/{k.GetProperty("segment").GetString()}" == list).GetProperty("entries").EnumerateArray().Select(Id)];

    /// <summary>A saved service, accommodation and tool, each with the body it was saved with.</summary>
    private static async Task<(string List, Guid Id, object Body)[]> OneOfEachAsync(HttpClient layla)
    {
        Guid discipline = await CreateAsync(layla, Disciplines, Entry("SPEECH"));
        List<(string, Guid, object)> made = [];
        foreach ((string list, object body) in new[]
        {
            (Services, Service("SERVICE")), (Accommodations, Entry("ACCOMMODATION", new { type = "Tests" })), (Tools, Entry("TOOL", new { discipline })),
        })
        {
            made.Add((list, await CreateAsync(layla, list, body), body));
        }

        return [.. made];
    }

    private static object Service(string code, string mode = "Both", int sessionMinutes = 45, int sessionsPerWeek = 2, string name = "Entry") =>
        Entry(code, new { mode, sessionMinutes, sessionsPerWeek }, name);

    private static object Entry(string code, object? attributes = null, string name = "Entry", Guid? parentId = null, object? links = null) =>
        Named(code, name, parentId, attributes, links);

    private static void AssertService(JsonElement service, string nameEn, string mode, int sessionMinutes, int sessionsPerWeek)
    {
        Assert.Equal(nameEn, service.GetProperty("nameEn").GetString());
        JsonElement attributes = service.GetProperty("attributes");
        Assert.Equal(mode, attributes.GetProperty("mode").GetString());
        Assert.Equal(sessionMinutes, attributes.GetProperty("sessionMinutes").GetInt32());
        Assert.Equal(sessionsPerWeek, attributes.GetProperty("sessionsPerWeek").GetInt32());
    }
}
