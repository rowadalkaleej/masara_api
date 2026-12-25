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
    private const string Ranges = $"{Catalog}/age-ranges";
    private const string Templates = $"{Catalog}/iep-templates";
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
    public async Task TheDefaultTemplateOfAnAgeRange_IsNotDeleted_WhileItIsMarked()
    {
        using HttpClient layla = await LaylaAsync();
        Guid range = await CreateAsync(layla, Ranges, Named("EARLY", attributes: new { startMonths = 0, endMonths = 36 }));
        Guid template = await CreateAsync(layla, Templates, Template("EARLY", range));
        Guid other = await CreateAsync(layla, Templates, Template("OTHER", range));
        await SendAsync(layla, HttpMethod.Put, $"{Ranges}/{range}/default-template/{template}", null, HttpStatusCode.OK);

        await AssertInUseAsync(layla, $"{Templates}/{template}", "catalog.default_template");
        await SendAsync(layla, HttpMethod.Put, $"{Ranges}/{range}/default-template/{other}", null, HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Delete, $"{Templates}/{template}", null, HttpStatusCode.NoContent);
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

    /// <summary>The delete is refused, the answer names what uses the entry, and the usage route says the same.</summary>
    private static async Task AssertInUseAsync(HttpClient client, string url, string kind)
    {
        JsonElement refused = await SendAsync(client, HttpMethod.Delete, url, null, HttpStatusCode.Conflict);
        Assert.EndsWith(".in_use", refused.GetProperty("code").GetString(), StringComparison.Ordinal);
        Assert.Contains((await GetAsync(client, $"{url}/usage")).EnumerateArray(), u => u.GetProperty("kind").GetString() == kind && u.GetProperty("count").GetInt32() == 1);
        await GetAsync(client, url);
    }

    private static object Template(string code, Guid ageRange) => Named(code, attributes: new
    {
        length = "EndOfAcademicYear", noticeDays = 14, graceDays = 7, behaviourPlan = "Hidden", transitionPlan = "Hidden", familyRole = "Hidden",
        consultation = "Hidden", masteryRule = new { sessions = 3, consecutive = true },
    }, links: new { ageRanges = new[] { ageRange } });
}
