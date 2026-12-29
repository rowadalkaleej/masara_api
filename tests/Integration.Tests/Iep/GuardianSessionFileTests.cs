using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 90: which files of a session a guardian sees, who decides that, and when they are told.</summary>
public sealed class GuardianSessionFileTests(ApiFactory factory) : SessionFileTestBase(factory)
{
    private const string ToSeeKey = "iep.session_file_to_see";
    private const string NewsKey = "iep.news_to_read";

    [Fact]
    public async Task AFile_IsSeen_OnlyWhileItIsShown_AndItsSessionIsReadByTheGuardian()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await ShowSessionsAsync(r, true);
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        await AssertSeenAsync(false);

        await ReadAsync(TryShowFileAsync(r.Huda, session, file));
        await AssertSeenAsync(true);
        JsonElement seen = Assert.Single(await FilesOfAsync(father, r));
        Assert.Equal("contentType fileName id kind sizeBytes", string.Join(' ', seen.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
        Assert.Equal((Id(file), "Photo"), (Id(seen), Text(seen, "kind")));

        await ReadAsync(TryHideSessionAsync(r.Huda, session, true));
        await AssertSeenAsync(false);
        await ReadAsync(TryHideSessionAsync(r.Huda, session, false));
        await ShowSessionsAsync(r, false);
        await AssertSeenAsync(false);
        await ShowSessionsAsync(r, true);
        await AssertSeenAsync(true);

        // An IEP that ended allows it like the session itself.
        await ReadAsync(TryCompleteAsync(r.Huda, r.Iep));
        await AssertSeenAsync(true);
        await ReadAsync(TryShowFileAsync(r.Huda, session, file, false));
        await AssertSeenAsync(false);

        async Task AssertSeenAsync(bool isSeen)
        {
            using HttpResponseMessage opened = await TryOpenAsGuardianAsync(father, r, file);
            Assert.Equal(isSeen ? HttpStatusCode.OK : HttpStatusCode.NotFound, opened.StatusCode);
            Assert.Equal(isSeen ? 1 : 0, (await FilesOfAsync(father, r)).Length);
        }
    }

    [Fact]
    public async Task AFileThatTheySaw_IsGoneForThem_OnceItIsRemoved()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await ShowSessionsAsync(r, true);
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        await ReadAsync(TryShowFileAsync(r.Huda, session, file));
        (await TryOpenAsGuardianAsync(father, r, file)).EnsureSuccessStatusCode();
        await DrainOutboxAsync();
        await SendAsync(father, HttpMethod.Post, "/api/v1/notifications/me/read-all", null, HttpStatusCode.NoContent);

        await ReadAsync(TryRemoveFileAsync(r.Huda, session, file, "سبب"));

        Assert.Empty(await FilesOfAsync(father, r));
        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, TryOpenAsGuardianAsync(father, r, file));

        // Nor are they told of it when the session is shown to them again.
        await ReadAsync(TryHideSessionAsync(r.Huda, session, true));
        await ReadAsync(TryHideSessionAsync(r.Huda, session, false));
        await ShowSessionsAsync(r, false);
        await ShowSessionsAsync(r, true);
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(father, ToSeeKey));
    }

    /// <summary>It was shown while they did not read the session, and removed before they did.</summary>
    [Fact]
    public async Task AFileThatIsRemovedBeforeTheyReadItsSession_IsNeverTold()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        await ReadAsync(TryShowFileAsync(r.Huda, session, file));
        await ReadAsync(TryRemoveFileAsync(r.Huda, session, file, "سبب"));

        await ReadAsync(TryHideSessionAsync(r.Huda, session, true));
        await ShowSessionsAsync(r, true);
        await ReadAsync(TryHideSessionAsync(r.Huda, session, false));
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(father, ToSeeKey));
    }

    [Fact]
    public async Task ADraftOrIncompleteSession_ShowsNoFile_UntilItIsComplete()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await ShowSessionsAsync(r, true);
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        JsonElement file = FilesIn(await AddFileAsync(r.Mohamed, session, "Photo"))[0];
        await ReadAsync(TryShowFileAsync(r.Huda, session, file));

        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, TryOpenAsGuardianAsync(father, r, file));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Record(), finishLater: true));
        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, TryOpenAsGuardianAsync(father, r, file));
        await ReadAsync(TryCompleteSessionAsync(r.Mohamed, session, Record(Score(Own(r.Iep, Looks), 5))));
        Assert.Equal(HttpStatusCode.OK, (await TryOpenAsGuardianAsync(father, r, file)).StatusCode);
    }

    [Fact]
    public async Task OnlyASupervisorShowsAFile_AndOnlyTheChildsGuardianOpensIt_WhichIsLogged()
    {
        using Recording r = await RecordingAsync();
        await RegisterAsync(r.World.Ahmed, Riyadh, "1800000002");
        using HttpClient father = await GuardianAsync(SalemsPhone);
        using HttpClient other = await GuardianAsync("0580000002");
        await ShowSessionsAsync(r, true);
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryShowFileAsync(reader, session, file));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryShowFileAsync(r.World.Omar, session, file));
        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, TryShowFileAsync(r.Huda, r.Sessions[1], file));
        await AssertInvalidAsync(TryShowFileAsync(r.Huda, session, file, null), "isShown");

        JsonElement read = await ReadAsync(TryShowFileAsync(r.Huda, session, file));

        Assert.True(Is(FilesIn(read)[0], "isShownToGuardian") && Is(FilesIn(read)[0], "canShow"));
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal("SessionFileGuardianViewChanged", Text(line, "kind"));
        Assert.Equal([("fileKind", null, "Photo"), ("fileShown", "false", "true")], ChangesOf(line));
        foreach (HttpClient stranger in new[] { other, r.Huda, r.Mohamed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryOpenAsGuardianAsync(stranger, r, file));
        }

        // The routes of the staff are not for them.
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryOpenFileAsync(father, session, file));
        (await TryOpenAsGuardianAsync(father, r, file)).EnsureSuccessStatusCode();
        Assert.Single(await ListAsync(r.Huda, SessionUrl(session, $"/files/{Id(file)}/openings")));
    }

    [Fact]
    public async Task TheyAreToldOnceADay_WhileTheyHaveNotReadIt_AndNotWhenAFileIsHidden()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        JsonElement session = await CompleteWithFileAsync(r);
        await AddFileAsync(r.Mohamed, session, "Audio");
        JsonElement[] files = FilesIn(await AddFileAsync(r.Mohamed, session, "Video"));

        // While they do not read the session there is nothing to see.
        await ReadAsync(TryShowFileAsync(r.Huda, session, files[0]));
        Assert.Empty(await ToldNowAsync());
        await ShowSessionsAsync(r, true);

        await ReadAsync(TryShowFileAsync(r.Huda, session, files[1]));
        await ReadAsync(TryShowFileAsync(r.Huda, session, files[2]));
        JsonElement told = Assert.Single(await ToldNowAsync());
        Assert.Equal($"/my-children/{r.World.Student}/iep#sessions", Text(told, "link"));

        // The one of yesterday is still unread, and they are told all the same, with a link.
        await ReadAsync(TryShowFileAsync(r.Huda, session, files[2], false));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient later = await GuardianAsync(SalemsPhone);
        Factory.Console.Clear();
        await ReadAsync(TryShowFileAsync(huda, session, files[2]));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(later, ToSeeKey)).Length);
        Assert.Single(LinksSent());

        await ReadAllAsync(later);
        await ReadAsync(TryShowFileAsync(huda, session, files[2], false));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(later, ToSeeKey)).Length);

        // Shown, and hidden before the message goes out.
        await ReadAsync(TryShowFileAsync(huda, session, files[2]));
        await ReadAsync(TryShowFileAsync(huda, session, files[2], false));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(later, ToSeeKey)).Length);
        await ReadAsync(TryShowFileAsync(huda, session, files[2]));
        await DrainOutboxAsync();
        Assert.Equal(3, (await ToldAsync(later, ToSeeKey)).Length);
        Assert.Single(LinksSent());

        // Stored with the student, so that an erasure finds it.
        Assert.Equal(0, await Factory.ScalarAsync<long>(
            "select count(*) from notifications.notifications where \"TemplateKey\" = 'iep.session_file_to_see' and \"StudentId\" is null"));

        async Task<JsonElement[]> ToldNowAsync()
        {
            await DrainOutboxAsync();
            return await ToldAsync(father, ToSeeKey);
        }
    }

    [Fact]
    public async Task OnTheMainChannel_TheyGetOneLinkADay_TogetherWithWhateverElseIsNew()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await ShowSessionsAsync(r, true);
        JsonElement session = await CompleteWithFileAsync(r);
        await AddFileAsync(r.Mohamed, session, "Audio");
        JsonElement[] files = FilesIn(await AddFileAsync(r.Mohamed, session, "Video"));
        await DrainOutboxAsync();
        await ReadAllAsync(father);
        await Factory.ExecuteAsync("delete from notifications.deliveries");
        Factory.Console.Clear();
        int news = (await ToldAsync(father, NewsKey)).Length;

        await ReadAsync(TryShowFileAsync(r.Huda, session, files[0]));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(father, ToSeeKey));
        Assert.EndsWith(
            $"| مسارة | http://localhost:4200/my-children/{r.World.Student}/iep#sessions", Assert.Single(LinksSent()).TrimEnd(), StringComparison.Ordinal);

        // Unread, it does not hold back other news of the day, which come in the app alone.
        await ShowSessionAgainAsync(r.Huda);
        Assert.Equal(news + 1, (await ToldAsync(father, NewsKey)).Length);
        await ReadAllAsync(father);
        await ReadAsync(TryShowFileAsync(r.Huda, session, files[1]));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(father, ToSeeKey)).Length);
        Assert.Single(LinksSent());

        // On the next day the other news come first. Unread, they do not hold back the message about the file in the app.
        MoveToDate(Wednesday, 10);
        Factory.Console.Clear();
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient later = await GuardianAsync(SalemsPhone);
        await ShowSessionAgainAsync(huda);
        await ReadAsync(TryShowFileAsync(huda, session, files[2]));
        await DrainOutboxAsync();
        Assert.Equal(3, (await ToldAsync(later, ToSeeKey)).Length);
        Assert.Single(LinksSent());

        async Task ShowSessionAgainAsync(HttpClient supervisor)
        {
            await ReadAsync(TryHideSessionAsync(supervisor, session, true));
            await ReadAsync(TryHideSessionAsync(supervisor, session, false));
            await DrainOutboxAsync();
        }
    }

    /// <summary>A Supervisor shows the files before the guardians read the session. They are told when they do, once.</summary>
    [Theory]
    [InlineData("signed")]
    [InlineData("completed")]
    [InlineData("no longer hidden")]
    [InlineData("session details turned on")]
    public async Task FilesThatWereShownBefore_AreToldOnce_WhenTheSessionIsTheirsToRead(string how)
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await ShowSessionsAsync(r, how != "session details turned on");
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AddFileAsync(r.Mohamed, session, "Photo");
        session = await AddFileAsync(r.Mohamed, session, "Video");
        object record = Record(Score(Own(r.Iep, Looks), 5));
        if (how == "completed")
        {
            await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Record(), finishLater: true));
        }

        if (how == "no longer hidden")
        {
            await ReadAsync(TryHideSessionAsync(r.Huda, session, true));
        }

        foreach (JsonElement file in FilesIn(session))
        {
            await ReadAsync(TryShowFileAsync(r.Huda, session, file));
        }

        if (how is "no longer hidden" or "session details turned on")
        {
            await ReadAsync(TrySignSessionAsync(r.Mohamed, session, record));
        }

        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(father, ToSeeKey));

        switch (how)
        {
            case "signed":
                await ReadAsync(TrySignSessionAsync(r.Mohamed, session, record));
                break;
            case "completed":
                await ReadAsync(TryCompleteSessionAsync(r.Mohamed, session, record));
                break;
            case "no longer hidden":
                await ReadAsync(TryHideSessionAsync(r.Huda, session, false));
                break;
            default:
                await ShowSessionsAsync(r, true);
                break;
        }

        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(father, ToSeeKey));

        // Whatever happens to the session after that is not told again, also when they have read the message.
        await SendAsync(father, HttpMethod.Post, "/api/v1/notifications/me/read-all", null, HttpStatusCode.NoContent);
        await ReadAsync(TryHideSessionAsync(r.Huda, session, true));
        await ReadAsync(TryHideSessionAsync(r.Huda, session, false));
        await ReadAsync(TryChangeSessionAsync(r.Huda, session, Record(Score(Own(r.Iep, Looks), 6))));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(father, ToSeeKey));
    }

    /// <summary>The staff go on, and what they show waits until the guardians are let in again.</summary>
    [Fact]
    public async Task WhileTheStudentIsSuspended_NoFileIsThere_AndNobodyIsTold_AndOnceItIsLiftedAllAre()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await Suspending.AddBrotherAsync(r.World.Ahmed, Riyadh, r.World.Student, "1800000019");
        await ShowSessionsAsync(r, true);
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement[] files = FilesIn(await AddFileAsync(r.Mohamed, session, "Video"));
        await ReadAsync(TryShowFileAsync(r.Huda, session, files[0]));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(father, ToSeeKey));
        await SendAsync(father, HttpMethod.Post, "/api/v1/notifications/me/read-all", null, HttpStatusCode.NoContent);
        await Suspending.SuspendAsync(r.World.Ahmed, r.World.Student);

        await ReadAsync(TryShowFileAsync(r.Huda, session, files[1]));
        await DrainOutboxAsync();

        foreach (JsonElement file in files)
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryOpenAsGuardianAsync(father, r, file));
        }

        await Suspending.LiftAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();
        Assert.Equal(2, (await FilesOfAsync(father, r)).Length);
        foreach (JsonElement file in files)
        {
            (await TryOpenAsGuardianAsync(father, r, file)).EnsureSuccessStatusCode();
        }

        // Only of the first one, before the suspension.
        Assert.Single(await ToldAsync(father, ToSeeKey));
    }

    /// <summary>What went out on the main channel about a child.</summary>
    private string[] LinksSent() => [.. Factory.Console.Lines.Where(l => l.Contains("/my-children/", StringComparison.Ordinal))];

    private static Task ReadAllAsync(HttpClient guardian) =>
        SendAsync(guardian, HttpMethod.Post, "/api/v1/notifications/me/read-all", null, HttpStatusCode.NoContent);

    private static Task<HttpResponseMessage> TryOpenAsGuardianAsync(HttpClient client, Recording r, JsonElement file) =>
        client.GetAsync(TestApi.Url($"/api/v1/iep/my-children/{r.World.Student}/ieps/{Id(r.Iep)}/session-files/{Id(file)}"));

    /// <summary>All files on the first page of the sessions.</summary>
    private static async Task<JsonElement[]> FilesOfAsync(HttpClient guardian, Recording r) =>
    [
        .. (await GetAsync(guardian, $"/api/v1/iep/my-children/{r.World.Student}/ieps/{Id(r.Iep)}/sessions")).GetProperty("items").EnumerateArray()
            .SelectMany(FilesIn),
    ];

    private static async Task ShowSessionsAsync(Recording r, bool isOn) => await ReadAsync(TryPutAsync(
        r.Huda, await OnlyIepAsync(r.Huda, r.World.Student), "guardian-view", new { guardianSees = isOn ? [.. GoalsAndServices, SessionPart] : GoalsAndServices }));
}
