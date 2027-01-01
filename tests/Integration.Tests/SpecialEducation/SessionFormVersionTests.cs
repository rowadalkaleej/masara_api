using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>A change of a session form is a Draft until the Head Supervisor publishes it. What an IEP asks of the versions is in
/// <c>SessionFormVersionOfIepTests</c>.</summary>
public sealed class SessionFormVersionTests(ApiFactory factory) : MedicalLinkTestBase(factory)
{
    private const string Before = "BeforeSession";
    private const string Conflict = "common.concurrency_conflict";
    private const string Unchanged = "catalog.session_forms.nothing_to_publish";
    private const string NeverPublished = "catalog.session_forms.never_published";
    private const string NoVersion = "catalog.session_forms.version_not_found";
    private const string NotLatest = "catalog.session_forms.not_latest_version";
    private const string Applied = "catalog.session_forms.already_applied";

    [Fact]
    public async Task ANewForm_IsOfferedNowhere_UntilItIsPublished()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla);
        using HttpClient mohamed = await MohamedAsync();
        await SendAsync(layla, HttpMethod.Put, $"{Catalog}/standard-set/{w.Form}", null, HttpStatusCode.NoContent);

        JsonElement page = await VersionsAsync(mohamed, w.Form);
        Assert.True(page.GetProperty("hasUnpublishedChanges").GetBoolean());
        Assert.Empty(page.GetProperty("versions").EnumerateArray());
        Assert.Equal([(w.Form, false)], await DraftsAsync(mohamed));
        Assert.Equal(["DEFAULT"], Codes((await FittingAsync(mohamed, w)).EnumerateArray()));
        Assert.Empty((await GetAsync(mohamed, $"{Catalog}/offer/session-forms")).EnumerateArray());

        // Whoever maintains the catalog still sees it.
        Assert.Contains("FORM", Codes(await ItemsAsync(layla, SessionForms)));
        JsonElement marked = (await GetAsync(layla, $"{Catalog}/standard-set")).GetProperty("kinds").EnumerateArray()
            .Single(k => k.GetProperty("segment").GetString() == "session-forms");
        Assert.Equal(["FORM"], Codes(marked.GetProperty("entries").EnumerateArray()));

        await layla.PublishSessionFormAsync(w.Form);

        Assert.Empty(await DraftsAsync(mohamed));
        Assert.Equal(["DEFAULT", "FORM"], Codes((await FittingAsync(mohamed, w)).EnumerateArray()));
        Assert.Equal(["FORM"], Codes((await GetAsync(mohamed, $"{Catalog}/offer/session-forms")).EnumerateArray()));
    }

    [Fact]
    public async Task AChange_StaysInTheDraft_UntilItIsPublishedAsTheNextVersion_AndAVersionNeverChanges()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla, "Slept well?");
        await layla.PublishSessionFormAsync(w.Form, reachesActiveIeps: true);
        await AssertRefusedAsync(layla, w.Form, "publish", new { reachesActiveIeps = true }, HttpStatusCode.Conflict, Unchanged);

        await SaveAsync(layla, w, ["Calm?", "What helped?"], "Photo");
        await Factory.SetNameEnAsync("layla@masara.test", "Layla Hassan");

        // The Draft has it, and what an IEP gets is as it was.
        Assert.Equal(["Calm?", "What helped?"], Asks((await GetAsync(layla, $"{SessionForms}/{w.Form}")).GetProperty("attributes")));
        JsonElement fitting = await FormAsync(layla, w);
        Assert.Equal(["Slept well?"], Asks(fitting));
        Assert.Equal((0, 1), (fitting.GetProperty("requiredAttachments").GetArrayLength(), fitting.GetProperty("versionNumber").GetInt32()));
        await SendAsync(layla, HttpMethod.Put, $"{Catalog}/standard-set/{w.Form}", null, HttpStatusCode.NoContent);
        JsonElement offered = Assert.Single((await GetAsync(layla, $"{Catalog}/offer/session-forms")).EnumerateArray());
        Assert.Equal(["Slept well?"], Asks(offered.GetProperty("attributes")));
        Assert.Equal([(w.Form, true)], await DraftsAsync(layla));
        JsonElement first = Assert.Single((await VersionsAsync(layla, w.Form)).GetProperty("versions").EnumerateArray());

        JsonElement published = await layla.PublishSessionFormAsync(w.Form);

        Assert.Equal(w.Form, Id(published));
        fitting = await FormAsync(layla, w);
        Assert.Equal(["Calm?", "What helped?"], Asks(fitting));
        Assert.Equal((1, 2), (fitting.GetProperty("requiredAttachments").GetArrayLength(), fitting.GetProperty("versionNumber").GetInt32()));
        JsonElement page = await VersionsAsync(layla, w.Form);
        Assert.False(page.GetProperty("hasUnpublishedChanges").GetBoolean());
        JsonElement[] versions = [.. page.GetProperty("versions").EnumerateArray()];
        Assert.Equal([(2, false), (1, true)], versions.Select(v => (v.GetProperty("number").GetInt32(), v.GetProperty("reachesActiveIeps").GetBoolean())));
        Assert.Equal(("layla", "Layla Hassan"), (versions[0].GetProperty("publishedByName").GetString(), versions[0].GetProperty("publishedByNameEn").GetString()));
        Assert.True(JsonElement.DeepEquals(first, versions[1]));
    }

    [Fact]
    public async Task Publishing_AsksForAChoice()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla);

        await AssertInvalidAsync(layla, $"{SessionForms}/{w.Form}/publish", new { }, "reachesActiveIeps");

        Assert.Empty((await VersionsAsync(layla, w.Form)).GetProperty("versions").EnumerateArray());
    }

    [Fact]
    public async Task ADraftThatIsDiscarded_IsWhatWasPublishedAgain_AndTheRestOfTheEntryStays()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla, "Slept well?");
        await AssertRefusedAsync(layla, w.Form, "discard-draft", null, HttpStatusCode.Conflict, NeverPublished);
        await layla.PublishSessionFormAsync(w.Form);
        JsonElement before = (await GetAsync(layla, $"{SessionForms}/{w.Form}")).GetProperty("attributes");
        await SaveAsync(layla, w, ["Calm?"], "Photo", name: "Renamed");

        JsonElement discarded = await PostAsync(layla, w.Form, "discard-draft", null);

        // With the ids of the questions.
        Assert.True(JsonElement.DeepEquals(before, discarded.GetProperty("attributes")));
        Assert.Equal("Renamed FORM", discarded.GetProperty("nameEn").GetString());
        Assert.False((await VersionsAsync(layla, w.Form)).GetProperty("hasUnpublishedChanges").GetBoolean());
        JsonElement line = (await ItemsAsync(layla, $"/api/v1/audit?entity=ReferenceDefinition&entityId={w.Form}"))[0];
        Assert.Equal(["Attributes"], Texts(line.GetProperty("changedColumns")));

        // Nothing is left to discard, and that changes nothing.
        Assert.Equal(Version(discarded), Version(await PostAsync(layla, w.Form, "discard-draft", null)));
    }

    [Fact]
    public async Task Names_Links_AndAges_HaveNoDraft()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla, "Slept well?");
        await layla.PublishSessionFormAsync(w.Form);
        Guid motor = await CreateAsync(layla, Disciplines, Named("MOTOR"));
        Guid category = await CategoryAsync(layla, "CAT");
        Guid range = await CreateAsync(layla, $"{Catalog}/age-ranges", Named("YOUNG", attributes: new { startMonths = 0, endMonths = 36 }));
        JsonElement questions = (await GetAsync(layla, $"{SessionForms}/{w.Form}")).GetProperty("attributes").GetProperty("questions");

        await SendAsync(layla, HttpMethod.Put, $"{SessionForms}/{w.Form}",
            Named("FORM", "Renamed", attributes: new { discipline = motor, category, questions }, links: new { ageRanges = new[] { range } }), HttpStatusCode.OK);

        JsonElement form = await FormAsync(layla, w with { Discipline = motor });
        Assert.Equal("Renamed FORM", form.GetProperty("nameEn").GetString());
        Assert.Equal((motor, category), (Id(form.GetProperty("discipline")), Id(form.GetProperty("category"))));
        Assert.Equal(range, Id(Assert.Single(form.GetProperty("ageRanges").EnumerateArray())));
        Assert.False((await VersionsAsync(layla, w.Form)).GetProperty("hasUnpublishedChanges").GetBoolean());
    }

    [Fact]
    public async Task OnlyWhoMaintainsTheCatalog_PublishesDiscardsAndApplies_AndTheStaffSeeHowItStands()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla);
        await layla.PublishSessionFormAsync(w.Form);
        using HttpClient guardian = await GuardianAsync();

        foreach (HttpClient other in (HttpClient[])[.. await ReadersAsync(), guardian])
        {
            await SendAsync(other, HttpMethod.Post, $"{SessionForms}/{w.Form}/publish", new { reachesActiveIeps = true }, HttpStatusCode.Forbidden);
            await SendAsync(other, HttpMethod.Post, $"{SessionForms}/{w.Form}/discard-draft", null, HttpStatusCode.Forbidden);
            await SendAsync(other, HttpMethod.Post, $"{SessionForms}/{w.Form}/versions/1/apply-to-active", null, HttpStatusCode.Forbidden);
            HttpStatusCode read = other == guardian ? HttpStatusCode.Forbidden : HttpStatusCode.OK;
            await SendAsync(other, HttpMethod.Get, $"{SessionForms}/{w.Form}/versions", null, read);
            await SendAsync(other, HttpMethod.Get, $"{SessionForms}/drafts", null, read);
        }
    }

    [Fact]
    public async Task OnlyTheLatestVersion_IsAppliedToTheActiveIeps_AndOnlyOnce()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla, "Slept well?");
        const string first = "versions/1/apply-to-active";
        const string second = "versions/2/apply-to-active";
        await AssertRefusedAsync(layla, w.Form, first, null, HttpStatusCode.NotFound, NoVersion);
        await layla.PublishSessionFormAsync(w.Form);
        await SaveAsync(layla, w, ["Calm?"]);
        await layla.PublishSessionFormAsync(w.Form);

        await AssertRefusedAsync(layla, w.Form, first, null, HttpStatusCode.Conflict, NotLatest);
        await AssertRefusedAsync(layla, w.Form, "versions/3/apply-to-active", null, HttpStatusCode.NotFound, NoVersion);
        await PostAsync(layla, w.Form, second, null);
        await AssertRefusedAsync(layla, w.Form, second, null, HttpStatusCode.Conflict, Applied);
        await Factory.SetNameEnAsync("layla@masara.test", "Layla Hassan");

        JsonElement[] versions = [.. (await VersionsAsync(layla, w.Form)).GetProperty("versions").EnumerateArray()];
        Assert.Equal([(true, "layla", "Layla Hassan"), (false, null, null)], versions.Select(v =>
            (v.GetProperty("reachesActiveIeps").GetBoolean(), v.GetProperty("appliedByName").GetString(), v.GetProperty("appliedByNameEn").GetString())));

        // Another kind of entry is no session form.
        await SendAsync(layla, HttpMethod.Get, $"{SessionForms}/{w.Discipline}/versions", null, HttpStatusCode.NotFound);
        await SendAsync(layla, HttpMethod.Post, $"{SessionForms}/{w.Discipline}/publish", new { reachesActiveIeps = true }, HttpStatusCode.NotFound);
    }

    /// <summary>Without it nobody can say that they saw what they publish.</summary>
    [Theory]
    [InlineData("publish")]
    [InlineData("discard-draft")]
    [InlineData("versions/1/apply-to-active")]
    public async Task WithoutTheVersionThatWasSeen_NothingIsPublishedDiscardedOrApplied(string action)
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla, "Slept well?");
        await layla.PublishSessionFormAsync(w.Form);
        await SaveAsync(layla, w, ["Seen?"]);
        string before = (await VersionsAsync(layla, w.Form)).GetRawText();
        object? body = action == "publish" ? new { reachesActiveIeps = true } : null;

        JsonElement refused = await SendAsync(layla, HttpMethod.Post, $"{SessionForms}/{w.Form}/{action}", body, HttpStatusCode.Conflict);

        Assert.Equal(Conflict, refused.GetProperty("code").GetString());
        Assert.Equal(before, (await VersionsAsync(layla, w.Form)).GetRawText());
        Assert.Equal(["Seen?"], Asks((await GetAsync(layla, $"{SessionForms}/{w.Form}")).GetProperty("attributes")));
        Assert.Equal(HttpStatusCode.OK, (await layla.ChangeSessionFormAsync(w.Form, action, body)).StatusCode);
    }

    /// <summary>Both saw the same Draft, and each waits for the one before it.</summary>
    [Theory]
    [InlineData("publish", "save")]
    [InlineData("save", "publish")]
    [InlineData("publish", "publish")]
    [InlineData("save", "discard-draft")]
    [InlineData("discard-draft", "publish")]
    [InlineData("apply", "save")]
    [InlineData("save", "apply")]
    [InlineData("apply", "publish")]
    [InlineData("publish", "apply")]
    [InlineData("apply", "apply")]
    public async Task OfTwoAtTheSameMoment_TheSecondGetsAConflict_AndNothingIsPublishedThatNobodySaw(string first, string second)
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla, "Slept well?");
        await layla.PublishSessionFormAsync(w.Form);
        await SaveAsync(layla, w, ["Seen?"]);
        uint seen = Version(await GetAsync(layla, $"{SessionForms}/{w.Form}"));

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from catalog.definitions where \"Id\" = @form for update", [("form", w.Form)], () => Send(first), () => Send(second));

        Assert.Equal(HttpStatusCode.OK, answers[0].StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, Conflict), (answers[1].StatusCode, await answers[1].CodeAsync()));
        JsonElement[] versions = [.. (await VersionsAsync(layla, w.Form)).GetProperty("versions").EnumerateArray()];
        string[][] asked = [.. versions.Select(Asks)];
        Assert.Equal(first == "publish" ? [["Seen?"], ["Slept well?"]] : [["Slept well?"]], asked);
        Assert.Equal(first == "apply", versions.Any(v => v.GetProperty("reachesActiveIeps").GetBoolean()));

        Task<HttpResponseMessage> Send(string what) => what == "save"
            ? TrySendAsync(layla, HttpMethod.Put, $"{SessionForms}/{w.Form}", Body(w, ["Unseen?"]), seen)
            : TrySendAsync(layla, HttpMethod.Post, $"{SessionForms}/{w.Form}/{(what == "apply" ? "versions/1/apply-to-active" : what)}", what == "publish" ? new { reachesActiveIeps = false } : null, seen);
    }

    [Fact]
    public async Task ADisciplineWhoseOnlyFormWasNeverPublished_HasNone()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla);
        await SetStateAsync(layla, await SharedDefaultAsync(layla), false);

        Assert.Equal(["DISC"], await WithoutAFormAsync());
        Assert.Equal(["NoSessionForm"], Texts((await GetAsync(layla, $"{Disciplines}/{w.Discipline}")).GetProperty("warnings")));

        await layla.PublishSessionFormAsync(w.Form);

        Assert.Empty(await WithoutAFormAsync());

        async Task<string[]> WithoutAFormAsync() => Codes((await GetAsync(layla, $"{Catalog}/gaps")).EnumerateArray()
            .Where(g => g.GetProperty("gap").GetString() == "NoSessionForm").Select(g => g.GetProperty("entry")));
    }

    [Fact]
    public async Task PublishingAndApplying_AreInTheHistoryOfTheForm_WithWhoAndWhen()
    {
        using HttpClient layla = await LaylaAsync();
        DateTimeOffset start = Factory.Clock.GetUtcNow();
        World w = await WorldAsync(layla);
        await layla.PublishSessionFormAsync(w.Form);
        await PostAsync(layla, w.Form, "versions/1/apply-to-active", null);

        JsonElement[] lines = [.. (await ItemsAsync(layla, $"/api/v1/audit?module=catalog&entityId={w.Form}"))
            .Where(l => l.GetProperty("entityName").GetString() == "SessionFormVersion")];

        Assert.Equal([$"Update {w.Form},1", $"Create {w.Form},1"], lines.Select(l => $"{l.GetProperty("action").GetString()} {l.GetProperty("entityId").GetString()}"));
        Assert.Equal(["AppliedAt", "AppliedBy", "ReachesActiveIeps"], Texts(lines[0].GetProperty("changedColumns")).Order(StringComparer.Ordinal));
        Assert.All(lines, l => Assert.Equal("layla@masara.test", l.GetProperty("userEmail").GetString()));
        JsonElement version = Assert.Single((await VersionsAsync(layla, w.Form)).GetProperty("versions").EnumerateArray());
        Assert.True(version.GetProperty("publishedAt").GetDateTimeOffset() >= start && version.GetProperty("appliedAt").GetDateTimeOffset() >= start);
    }

    [Fact]
    public async Task TheSharedDefaultForm_IsPublishedFromTheFirstStart_AndOnlyOnce()
    {
        using HttpClient layla = await LaylaAsync();
        Guid shared = Id(await GetAsync(layla, await SharedDefaultAsync(layla)));

        await Factory.SeedAsync();

        JsonElement page = await VersionsAsync(layla, shared);
        Assert.False(page.GetProperty("hasUnpublishedChanges").GetBoolean());
        JsonElement version = Assert.Single(page.GetProperty("versions").EnumerateArray());
        Assert.Equal((1, true), (version.GetProperty("number").GetInt32(), version.GetProperty("reachesActiveIeps").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, version.GetProperty("publishedBy").ValueKind);
    }

    [Fact]
    public async Task AFormThatNoIepHas_IsDeletedWithItsVersions()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await WorldAsync(layla);
        await layla.PublishSessionFormAsync(w.Form);

        await SendAsync(layla, HttpMethod.Delete, $"{SessionForms}/{w.Form}", null, HttpStatusCode.NoContent);

        await SendAsync(layla, HttpMethod.Get, $"{SessionForms}/{w.Form}/versions", null, HttpStatusCode.NotFound);
    }

    // ---- the form

    /// <summary>A discipline with a form that was never published.</summary>
    private sealed record World(Guid Discipline, Guid Form);

    private static async Task<World> WorldAsync(HttpClient layla, params string[] questions)
    {
        World w = new(await CreateAsync(layla, Disciplines, Named("DISC")), Guid.Empty);
        return w with { Form = await CreateAsync(layla, SessionForms, Body(w, questions)) };
    }

    private static object Body(World w, string[] questions, string? fileKind = null, string name = "Entry") => Named("FORM", name, attributes: new
    {
        discipline = w.Discipline,
        questions = questions.Select(q => new { text = new { ar = $"نص {q}", en = q }, timing = Before }),
        requiredAttachments = fileKind is null ? [] : new[] { new { fileKind } },
    });

    private static Task<JsonElement> SaveAsync(HttpClient layla, World w, string[] questions, string? fileKind = null, string name = "Entry") =>
        SendAsync(layla, HttpMethod.Put, $"{SessionForms}/{w.Form}", Body(w, questions, fileKind, name), HttpStatusCode.OK);

    private static async Task<JsonElement> PostAsync(HttpClient client, Guid form, string action, object? body)
    {
        HttpResponseMessage answer = await client.ChangeSessionFormAsync(form, action, body);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return await answer.ReadAsync<JsonElement>();
    }

    private static async Task AssertRefusedAsync(HttpClient client, Guid form, string action, object? body, HttpStatusCode status, string code)
    {
        HttpResponseMessage answer = await client.ChangeSessionFormAsync(form, action, body);
        Assert.Equal((status, code), (answer.StatusCode, await answer.CodeAsync()));
    }

    private static async Task<HttpResponseMessage> TrySendAsync(HttpClient client, HttpMethod method, string url, object? body, uint version)
    {
        using HttpRequestMessage request = new(method, TestApi.Url(url)) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        return await client.SendAsync(request);
    }

    // ---- reading it

    private static uint Version(JsonElement entry) => entry.GetProperty("version").GetUInt32();

    private static Task<JsonElement> VersionsAsync(HttpClient client, Guid form) => GetAsync(client, $"{SessionForms}/{form}/versions");

    /// <summary>The forms that are not published as they are, with whether they ever were.</summary>
    private static async Task<(Guid Form, bool IsPublished)[]> DraftsAsync(HttpClient client) =>
        [.. (await GetAsync(client, $"{SessionForms}/drafts")).EnumerateArray().Select(d => (Id(d), d.GetProperty("isPublished").GetBoolean()))];

    private static Task<JsonElement> FittingAsync(HttpClient client, World w) => GetAsync(client, $"{SessionForms}/fitting?disciplines={w.Discipline}");

    private static async Task<JsonElement> FormAsync(HttpClient client, World w) => (await FittingAsync(client, w)).EnumerateArray().Single(f => Id(f) == w.Form);

    private static string[] Asks(JsonElement of) =>
        [.. of.GetProperty("questions").EnumerateArray().Select(q => q.GetProperty("text").GetProperty("en").GetString()!)];
}
