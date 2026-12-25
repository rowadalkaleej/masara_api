using System.Net;
using System.Text.Json;
using BuildingBlocks.Definitions;
using BuildingBlocks.Outbox;
using Catalog.Contracts;
using Catalog.Contracts.OwnText;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// What keeps a catalog entry from being deleted beside the entries linked to it, and who deletes. Layla is the Head
/// Supervisor; Ahmed is an administrator, who maintains the older lists and deletes from none.
/// </summary>
public sealed class EntryDeleteTests(ApiFactory factory) : ChecklistTestBase(factory)
{
    private const string Disciplines = $"{Catalog}/disciplines";
    private const string Templates = $"{Catalog}/iep-templates";
    private const string Services = $"{Catalog}/services";
    private const string PlanTypes = $"{Catalog}/plan-types";
    private const string AssistiveTools = $"{Catalog}/assistive-tools";
    private const string Methods = $"{Catalog}/measurement-methods";
    private const string StandardSet = $"{Catalog}/standard-set";

    [Fact]
    public async Task AnAdministrator_AddsToAnOlderList_AndOnlyTheHeadSupervisorDeletesFromIt()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient ahmed = await AhmedAsync();
        DefinitionTypeSpec[] older = [.. CatalogDefinitions.Registry.All.Where(s => s.ManagePermission != CatalogPermissions.SpecialEducationManage)];
        Assert.NotEmpty(older);

        foreach (DefinitionTypeSpec kind in older)
        {
            string missing = $"{Catalog}/{kind.Segment}/{Guid.CreateVersion7()}";
            await SendAsync(ahmed, HttpMethod.Delete, missing, null, HttpStatusCode.Forbidden);
            await SendAsync(layla, HttpMethod.Delete, missing, null, HttpStatusCode.NotFound);
        }

        Guid strategy = await CreateAsync(ahmed, Strategies, Named("PLAY"));
        await SendAsync(ahmed, HttpMethod.Delete, $"{Strategies}/{strategy}", null, HttpStatusCode.Forbidden);
        await SendAsync(ahmed, HttpMethod.Post, $"{Strategies}/{strategy}/deactivate", null, HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Delete, $"{Strategies}/{strategy}", null, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AnEntryOfTheStandardSet_IsNotDeleted_UntilItIsTakenOut()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await CreateAsync(layla, Disciplines, Named("SPEECH"));
        await SendAsync(layla, HttpMethod.Put, $"{StandardSet}/{discipline}", null, HttpStatusCode.NoContent);

        await AssertInUseAsync(layla, $"{Disciplines}/{discipline}", "catalog.standard_set");
        await SendAsync(layla, HttpMethod.Delete, $"{StandardSet}/{discipline}", null, HttpStatusCode.NoContent);
        await SendAsync(layla, HttpMethod.Delete, $"{Disciplines}/{discipline}", null, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AnEntryABranchEverSelected_IsNotDeleted()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient sara = await SaraAsync();
        Guid service = await EntryAsync(layla, Services, "SPEECH");

        foreach (string status in new[] { "Available", "Discontinued" })
        {
            await SendAsync(sara, HttpMethod.Put, $"{Catalog}/branches/{Riyadh}/services", new { kind = "Service", definitionId = service, status }, HttpStatusCode.OK);
            await AssertInUseAsync(layla, $"{Services}/{service}", "catalog.branch_services");
        }
    }

    /// <summary>The links are kept with the first entry, and read and edited on the other one too.</summary>
    [Theory]
    [InlineData(AssistiveTools, "planTypes", PlanTypes, "catalog.plan_type.assistiveTools")]
    [InlineData(AssistiveTools, "interventionTypes", Services, "catalog.service.assistiveTools")]
    [InlineData(PlanTypes, "strategies", Strategies, "catalog.teaching_strategy.planTypes")]
    [InlineData(PlanTypes, "interventions", Services, "catalog.service.planTypes")]
    public async Task AnEntryThatAnotherOneLists_IsNotDeleted_UntilItIsTakenOffThatList(string list, string name, string otherList, string kind)
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient ahmed = await AhmedAsync();
        Guid? category = list == AssistiveTools ? await EntryAsync(ahmed, $"{Catalog}/assistive-tool-categories", "CATEGORY") : null;
        Guid other = await EntryAsync(otherList == Services ? layla : ahmed, otherList, "OTHER");
        Guid entry = await EntryAsync(ahmed, list, "ENTRY", category, new Dictionary<string, Guid[]> { [name] = [other] });

        await AssertInUseAsync(layla, $"{list}/{entry}", kind);
        JsonElement saved = await GetAsync(ahmed, $"{list}/{entry}");
        await SendAsync(ahmed, HttpMethod.Put, $"{list}/{entry}",
            Named("ENTRY", parentId: category, attributes: saved.GetProperty("attributes"), links: new Dictionary<string, Guid[]> { [name] = [] }), HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Delete, $"{list}/{entry}", null, HttpStatusCode.NoContent);
        await SendAsync(layla, HttpMethod.Delete, $"{otherList}/{other}", null, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task TheMeasurementMethodOfASkillsMastery_IsNotDeleted_UntilTheSkillNamesAnother()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient ahmed = await AhmedAsync();
        Guid[] methods =
        [
            await CreateAsync(ahmed, Methods, Named("PERCENT", attributes: new { kind = "Percentage" })),
            await CreateAsync(ahmed, Methods, Named("COUNT", attributes: new { kind = "Frequency" })),
        ];
        Guid category = await CreateAsync(layla, $"{Catalog}/skill-categories", Named("CATEGORY", parentId: await CreateAsync(layla, Domains, Named("COG"))));
        object Skill(Guid method) => Named("SKILL", parentId: category, attributes: new
        {
            observableBehavior = Text("Asks for help"),
            mastery = new { text = Text("Most of the time"), methodId = method },
        });
        Guid skill = await CreateAsync(layla, $"{Catalog}/skills", Skill(methods[0]));

        await AssertInUseAsync(layla, $"{Methods}/{methods[0]}", "catalog.skill.mastery");
        await SendAsync(layla, HttpMethod.Put, $"{Catalog}/skills/{skill}", Skill(methods[1]), HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Delete, $"{Methods}/{methods[0]}", null, HttpStatusCode.NoContent);
        await AssertInUseAsync(layla, $"{Methods}/{methods[1]}", "catalog.skill.mastery");
    }

    [Fact]
    public async Task TheStandardTemplateAndTheSharedDefaultForm_AreNeverDeleted()
    {
        using HttpClient layla = await LaylaAsync();

        foreach ((string list, string code, string error) in new[]
        {
            (Templates, "STANDARD", "catalog.iep_templates.standard_not_deleted"),
            ($"{Catalog}/session-forms", "DEFAULT", "catalog.session_forms.shared_default_not_deleted"),
        })
        {
            Guid id = Id((await ItemsAsync(layla, list)).Single(e => e.GetProperty("code").GetString() == code));
            JsonElement refused = await SendAsync(layla, HttpMethod.Delete, $"{list}/{id}", null, HttpStatusCode.Conflict);
            Assert.Equal(error, refused.GetProperty("code").GetString());
            await GetAsync(layla, $"{list}/{id}");
        }
    }

    [Fact]
    public async Task ASkillItemAnOwnTextWasWrittenFor_IsNotDeleted()
    {
        using HttpClient layla = await LaylaAsync();
        Guid item = await RatedItemAsync(layla, await PlaceAsync(layla), "STORY");
        using (IServiceScope scope = Factory.Services.CreateScope())
        {
            SharedDbContext db = scope.ServiceProvider.GetRequiredService<SharedDbContext>();
            db.Outbox().Enqueue(new PendingObjectiveApproved(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.CreateVersion7(), Guid.CreateVersion7(), item,
                "يحكي قصة", "Tells a story", "في الفصل", "In class", "8 من 10", "8 of 10"));
            await db.SaveChangesAsync();
        }

        await Factory.ProcessOutboxAsync();
        await AssertInUseAsync(layla, $"{SkillItems}/{item}", "catalog.own_text");
    }

    [Fact]
    public async Task AChecklistNoDiagnosisUsed_IsDeletedWithItsVersions_AndItsItemsStay()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place, Item(place, "Points"), Item(place, "Waves")));
        Guid item = Id(ItemsOf(await GetAsync(layla, $"{Checklists}/{checklist}"))[0]);

        await AssertInUseAsync(layla, $"{SkillItems}/{item}", "catalog.checklist.items");
        await SendAsync(layla, HttpMethod.Delete, $"{Checklists}/{checklist}", null, HttpStatusCode.NoContent);
        await SendAsync(layla, HttpMethod.Get, $"{Checklists}/{checklist}", null, HttpStatusCode.NotFound);
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from catalog.checklist_versions"));

        await GetAsync(layla, $"{SkillItems}/{item}");
        await SendAsync(layla, HttpMethod.Delete, $"{SkillItems}/{item}", null, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AChecklistADiagnosisUsed_IsNotDeleted_NorIsAnItemThatOnlyAnOlderVersionHas()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        CheckItem withGoal = Item(place, "Points") with { Goal = Text("Communicates") };
        Guid checklist = await CreateAsync(layla, Checklists, Checklist(place, withGoal, Item(place, "Waves")));
        JsonElement[] items = ItemsOf(await GetAsync(layla, $"{Checklists}/{checklist}"));
        Guid objective = Id(await OnlyObjectiveAsync(layla, items[0]));
        await StartDiagnosisAsync(checklist, 1);

        await SaveAsync(layla, checklist, place, Item(place, "Waves") with { Id = Id(items[1]) });
        Assert.Equal(["2 current", "1 used"], await VersionsAsync(layla, checklist));

        await AssertInUseAsync(layla, $"{Checklists}/{checklist}", "catalog.used_versions");
        await AssertInUseAsync(layla, $"{SkillItems}/{Id(items[0])}", "catalog.checklist.items");
        await AssertInUseAsync(layla, $"{Objectives}/{objective}", "catalog.checklist.items");
    }

    /// <summary>A new entry of one of the lists above.</summary>
    private static Task<Guid> EntryAsync(HttpClient client, string list, string code, Guid? parentId = null, object? links = null) =>
        CreateAsync(client, list, Named(code, parentId: parentId, links: links, attributes: list switch
        {
            PlanTypes => new { role = "Component" },
            Services => new { mode = "Both" },
            _ => null,
        }));
}
