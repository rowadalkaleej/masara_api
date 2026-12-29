using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks;
using Integration.Tests.Diagnosis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>Which version of a session form the sessions of an IEP ask, and what publishing and applying one changes in them.</summary>
public sealed class SessionFormVersionOfIepTests(ApiFactory factory) : SessionFileTestBase(factory)
{
    private const string NewWording = "Another wording?";
    private const string Added = "Is it loud?";

    [Fact]
    public async Task ForNewIepsOnly_AnActiveIepKeepsWhatItAsks_UntilTheVersionIsApplied()
    {
        using Recording r = await AskedAsync();
        Guid form = FormIn(await OnlyIepAsync(r.Huda, r.World.Student));
        JsonElement complete = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AddFileAsync(r.Mohamed, complete, "Audio");
        await ReadAsync(TrySignSessionAsync(r.Mohamed, complete, Answered(complete, [(Slept, "نعم"), (Liked, "الكرة")], Score(Own(r.Iep, Looks), 5))));
        JsonElement draft = await StartAndLeaveAsync(r.Mohamed, r.Sessions[1]);
        await ReadAsync(TryRecordAsync(r.Mohamed, draft, Answered(draft, [(Slept, "لا")])));
        string[] before = [$"{Slept}=لا", $"{Mood}=", $"{Liked}=!", $"{Tired}="];

        await EditEntryAsync(r.World, FormUrl(form), a =>
        {
            a["questions"]![0]!["text"]!["en"] = NewWording;
            a["requiredAttachments"]!.AsArray().Add(new JsonObject { ["fileKind"] = "Photo" });
            Ask(a, Added);
        });
        await AssertAsksAsync(before, "Audio!");
        await r.World.Layla.PublishSessionFormAsync(form);
        await AssertAsksAsync(before, "Audio!");
        Assert.Equal(Slept, Text(QuestionsIn(await ReadSessionAsync(r.Mohamed, r.Sessions[2]))[0].GetProperty("text"), "en"));

        await ReadAsync(r.World.Layla.ChangeSessionFormAsync(form, "versions/2/apply-to-active"));

        // The answer keeps the wording of its question, and the Complete session is as it was.
        await AssertAsksAsync([.. before, $"{Added}=!"], "Audio!", "Photo!");
        Assert.Equal(NewWording, Text(QuestionsIn(await ReadSessionAsync(r.Mohamed, r.Sessions[2]))[0].GetProperty("text"), "en"));
        JsonElement read = await ReadSessionAsync(r.Huda, complete);
        Assert.Equal(("Complete", 0), (Text(read, "status"), MissingIn(read).Length));
        Assert.Equal([$"{Slept}=نعم", $"{Liked}=الكرة"], AnswersIn(read));

        // What is missing at the signature is the same.
        JsonElement refused = await ReadAsync(
            TrySignSessionAsync(r.Mohamed, draft, Record(Score(Own(r.Iep, Looks), 5))), HttpStatusCode.Conflict);
        Assert.Equal(["Answer", "File"], MissingIn(refused));
        Assert.Equal([Liked, Added], refused.GetProperty("questions").EnumerateArray().Select(q => Text(q.GetProperty("text"), "en")));
        Assert.Equal(["Audio", "Photo"], Strings(refused, "files").Order(StringComparer.Ordinal));

        async Task AssertAsksAsync(string[] answers, params string[] files)
        {
            JsonElement session = await ReadSessionAsync(r.Mohamed, draft);
            Assert.Equal(answers, AnswersIn(session));
            Assert.Equal(files, RequiredIn(session).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task AlsoForTheActiveIeps_TheVersionReachesOneThatHadStayedOnAnOlderOne()
    {
        using Recording r = await AskedAsync();
        Guid form = FormIn(await OnlyIepAsync(r.Huda, r.World.Student));
        await PublishWithAsync(r.World, form, "Second?");
        Assert.Equal([Slept, Mood, Liked, Tired], await AskedInAsync(r.Mohamed, r.Sessions[0]));

        await PublishWithAsync(r.World, form, "Third?", reachesActiveIeps: true);

        Assert.Equal([Slept, Mood, Liked, Tired, "Second?", "Third?"], await AskedInAsync(r.Mohamed, r.Sessions[0]));
    }

    [Fact]
    public async Task AnIepThatWasADraftWhenAVersionWasPublished_HoldsItFromItsActivationOn()
    {
        using SectionWorld w = await TuesdayAsync();
        Guid form = await FormAsync(w, "SPEECH-FORM", [], (Slept, "BeforeSession", true));
        JsonElement draft = await DraftAsync(w);
        await PublishWithAsync(w, form, "Second?");

        JsonElement iep = await ActivateSpeechAsync(w, draft);

        JsonElement session = (await SessionsOfAsync(w.Huda, iep, SessionServices(iep)[0]))[0];
        Assert.Equal([Slept, "Second?"], await AskedInAsync(w.Mohamed, session));
        await PublishWithAsync(w, form, "Third?");
        Assert.Equal([Slept, "Second?"], await AskedInAsync(w.Mohamed, session));
    }

    [Fact]
    public async Task AFormThatIsAddedToAnActiveIep_AndTheFormsOfTheNextIep_ComeWithTheLatestVersion()
    {
        using Recording r = await AskedAsync();
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        Guid form = FormIn(iep);
        await PublishWithAsync(r.World, form, "Second?");

        await ReadAsync(TryDeleteAsync(r.Huda, iep, $"session-forms/{Id(iep.GetProperty("sessionForms")[0])}"));
        await ReadAsync(TryPostAsync(r.Huda, iep, "session-forms", new { sessionFormId = form }));
        string[] second = [Slept, Mood, Liked, Tired, "Second?"];
        Assert.Equal(second, await AskedInAsync(r.Mohamed, r.Sessions[0]));
        await PublishWithAsync(r.World, form, "Third?");
        Assert.Equal(second, await AskedInAsync(r.Mohamed, r.Sessions[0]));

        JsonElement next = await PrepareNextAsync(r.Huda, r.Iep);
        await ReadAsync(TryPostAsync(r.Huda, next, "carry-over", new { objectiveIds = new[] { Id(Own(r.Iep, Looks)) } }));
        next = await ReadAsync(TryActivateNextAsync(r.Huda, await ReadyAsync(r.World, next), Id(r.Iep), End));
        JsonElement session = (await SessionsOfAsync(r.Huda, next, SessionServices(next)[0]))[0];
        Assert.Equal([.. second, "Third?"], await AskedInAsync(r.Mohamed, session));
    }

    [Fact]
    public async Task AReopenedIep_KeepsTheVersionThatItHad()
    {
        using Recording r = await AskedAsync();
        Guid form = FormIn(await OnlyIepAsync(r.Huda, r.World.Student));
        await ReadAsync(TryCompleteAsync(r.Huda, r.Iep));
        await PublishWithAsync(r.World, form, "Second?");

        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End));

        Assert.Equal([Slept, Mood, Liked, Tired], await AskedInAsync(r.Mohamed, r.Sessions[0]));
    }

    [Fact]
    public async Task AReopenedIep_AsksAVersionThatWasPublishedForTheActiveIepsTooWhileItWasEnded()
    {
        using Recording r = await AskedAsync();
        Guid form = FormIn(await OnlyIepAsync(r.Huda, r.World.Student));
        await ReadAsync(TryCompleteAsync(r.Huda, r.Iep));
        await PublishWithAsync(r.World, form, "Second?", reachesActiveIeps: true);

        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End));

        Assert.Equal([Slept, Mood, Liked, Tired, "Second?"], await AskedInAsync(r.Mohamed, r.Sessions[0]));
    }

    [Fact]
    public async Task TheVersionsOfAForm_SayHowManyActiveIepsHaveIt()
    {
        using SectionWorld w = await TuesdayAsync();
        Guid form = await FormAsync(w, "SPEECH-FORM", []);
        JsonElement draft = await DraftAsync(w);
        Assert.Equal(0, await CountAsync());

        JsonElement iep = await ActivateSpeechAsync(w, draft);
        Assert.Equal(1, await CountAsync());

        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        Assert.Equal(0, await CountAsync());

        async Task<int> CountAsync() => (await GetAsync(w.Layla, $"{FormUrl(form)}/versions")).GetProperty("activeIeps").GetInt32();
    }

    [Fact]
    public async Task AFormThatWasNeverPublished_ComesToNoDraft_AndIsRefusedByItsId()
    {
        using SectionWorld w = await TuesdayAsync();
        Guid form = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/session-forms",
            new { code = "NEW", nameAr = "جديد", nameEn = "New", attributes = new { discipline = w.Entries.Speech } }, HttpStatusCode.Created));

        JsonElement iep = await DraftAsync(w);

        Assert.Empty(iep.GetProperty("sessionForms").EnumerateArray());
        JsonElement offer = await GetAsync(w.Huda, $"{IepUrl(Id(iep))}/session-forms/offer");
        Assert.DoesNotContain(offer.GetProperty("sessionForms").EnumerateArray(), f => Id(f) == form);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.session_forms.not_offered", TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = form }));
    }

    /// <summary>What was there before the migrations: forms without versions, and IEPs that hold none.</summary>
    [Fact]
    public async Task AfterTheUpgrade_EveryFormHasItsContentAsVersion1_AndEveryIepAsksWhatItAskedBefore()
    {
        using Recording r = await AskedAsync();
        Guid form = FormIn(await OnlyIepAsync(r.Huda, r.World.Student));
        Guid unpublished = Id(await SendAsync(r.World.Layla, HttpMethod.Post, $"{Catalog}/session-forms",
            new { code = "OTHER", nameAr = "آخر", nameEn = "Other", attributes = new { discipline = r.World.Entries.Speech } }, HttpStatusCode.Created));
        await PrepareNextAsync(r.Huda, r.Iep);
        string before = (await ReadSessionAsync(r.Mohamed, r.Sessions[0])).GetProperty("questions").GetRawText();

        // On the shared database, where the people are. Whatever happens, it ends with the schema of now.
        await using (AsyncServiceScope services = Factory.Services.CreateAsyncScope())
        {
            (DbContext catalog, DbContext ieps) = (Context("catalog"), Context("iep"));
            try
            {
                await ieps.GetService<IMigrator>().MigrateAsync("20261229053943_RemovedSessionFilesKept");
                await catalog.GetService<IMigrator>().MigrateAsync("20261228215037_GuardianPartOfFilesGoes");
            }
            finally
            {
                await catalog.Database.MigrateAsync();
                await ieps.Database.MigrateAsync();
            }

            DbContext Context(string schema) => services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType)).Single(c => c.Model.GetDefaultSchema() == schema);
        }

        foreach (Guid each in new[] { form, unpublished })
        {
            JsonElement page = await GetAsync(r.World.Layla, $"{FormUrl(each)}/versions");
            JsonElement version = Assert.Single(page.GetProperty("versions").EnumerateArray());
            Assert.False(Is(page, "hasUnpublishedChanges"));
            Assert.Equal((1, true), (Number(version, "number"), Is(version, "reachesActiveIeps")));
        }

        // The Active IEP holds that version, and the Draft none.
        Assert.Equal(before, (await ReadSessionAsync(r.Mohamed, r.Sessions[0])).GetProperty("questions").GetRawText());
        await PublishWithAsync(r.World, form, "Second?");
        Assert.Equal(before, (await ReadSessionAsync(r.Mohamed, r.Sessions[0])).GetProperty("questions").GetRawText());
        Assert.Equal("Active 1, Draft -", await Factory.ScalarAsync<string>(
            """
            select string_agg(i."Status" || ' ' || coalesce(f."Version"::text, '-'), ', ' order by i."Status")
            from iep.iep_session_forms f join iep.ieps i on i."Id" = f."IepId"
            """));
    }

    private static string FormUrl(Guid form) => $"{Catalog}/session-forms/{form}";

    /// <summary>The only form of the IEP, by its id in the catalog.</summary>
    private static Guid FormIn(JsonElement iep) => Id(Assert.Single(iep.GetProperty("sessionForms").EnumerateArray().ToArray()).GetProperty("sessionForm"));

    /// <summary>Publishes the form with one more required question.</summary>
    private static async Task PublishWithAsync(SectionWorld w, Guid form, string question, bool reachesActiveIeps = false)
    {
        await EditEntryAsync(w, FormUrl(form), a => Ask(a, question));
        await w.Layla.PublishSessionFormAsync(form, reachesActiveIeps);
    }

    private static void Ask(JsonObject attributes, string question) => attributes["questions"]!.AsArray().Add(
        new JsonObject { ["text"] = new JsonObject { ["ar"] = $"سؤال: {question}", ["en"] = question }, ["timing"] = "BeforeSession", ["required"] = true });

    private static async Task<IEnumerable<string?>> AskedInAsync(HttpClient client, JsonElement session) =>
        QuestionsIn(await ReadSessionAsync(client, session)).Select(q => Text(q.GetProperty("text"), "en"));
}
