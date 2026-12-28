using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Conversations;
using Integration.Tests.Students;

namespace Integration.Tests.Configuration;

/// <summary>The setting that closes the Guardian portal: who changes it, the note, and the audit log. Khaled is a guardian, Huda a
/// Supervisor, Layla the Head Supervisor and Ahmed the Organization Administrator. All values are made up.</summary>
public sealed class GuardianPortalSettingTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task TheOrganizationAdministratorAndTheHeadSupervisor_CloseAndOpenIt()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement untouched = await GuardianPortal.ReadAsync(await w.LaylaAsync());
        Assert.False(Flag(untouched, "isClosed"));
        Assert.False(IsSet(untouched, "changedAt"));

        foreach ((HttpClient client, string email) in new[] { (await w.LaylaAsync(), "layla@masara.test"), (await w.AhmedAsync(), ApiFactory.Ahmed) })
        {
            string name = await Factory.ScalarAsync<string>("select \"FullName\" from identity.users where \"NormalizedEmail\" = upper(@email)", ("email", email));
                await GuardianPortal.CloseAsync(client);
            JsonElement closed = await GuardianPortal.ReadAsync(client);
            Assert.True(Flag(closed, "isClosed"));
            Assert.Equal(name, Text(closed, "changedByName"));
            Assert.True(IsSet(closed, "changedAt"));

                await GuardianPortal.OpenAsync(client);
            Assert.False(Flag(await GuardianPortal.ReadAsync(client), "isClosed"));
        }
    }

    [Fact]
    public async Task NobodyElse_ReadsOrChangesIt()
    {
        using ConversationWorld w = await WorldAsync();

        foreach (HttpClient other in new[] { await w.KhaledAsync(), await w.HudaAsync(), await w.SaraAsync(), await w.NoraAsync(), await w.CareTeamMemberAsync() })
        {
            await SchoolWorld.SendAsync(other, HttpMethod.Get, GuardianPortal.Path, null, HttpStatusCode.Forbidden);
            await SchoolWorld.SendAsync(other, HttpMethod.Post, $"{GuardianPortal.Path}/close", new { }, HttpStatusCode.Forbidden);
            await SchoolWorld.SendAsync(other, HttpMethod.Post, $"{GuardianPortal.Path}/open", null, HttpStatusCode.Forbidden);
            await GuardianPortal.SaveNoteAsync(other, null, "Back soon", HttpStatusCode.Forbidden);
        }

        Assert.False(Flag(await GuardianPortal.NoticeAsync(Factory), "isClosed"));
    }

    [Fact]
    public async Task TheNote_IsShownWithoutASignIn_WhileItIsClosed()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();

        await GuardianPortal.CloseAsync(layla, "  نفتح يوم الأحد  ", "We open on Sunday");
        JsonElement notice = await GuardianPortal.NoticeAsync(Factory);
        Assert.Equal((true, "نفتح يوم الأحد", "We open on Sunday"), (Flag(notice, "isClosed"), Text(notice, "noteAr"), Text(notice, "noteEn")));
        // Nothing about who closed it.
        Assert.Equal(["isClosed", "noteAr", "noteEn"], notice.EnumerateObject().Select(p => p.Name));

        // Both are optional, and closing it again replaces them.
        await GuardianPortal.CloseAsync(layla, " ", "Back soon");
        notice = await GuardianPortal.NoticeAsync(Factory);
        Assert.Equal((null, "Back soon"), (Text(notice, "noteAr"), Text(notice, "noteEn")));

        await GuardianPortal.OpenAsync(layla);
        notice = await GuardianPortal.NoticeAsync(Factory);
        Assert.Equal((false, null, null), (Flag(notice, "isClosed"), Text(notice, "noteAr"), Text(notice, "noteEn")));
    }

    [Fact]
    public async Task ANoteThatIsTooLong_IsRefused_AndNothingCloses()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();

        JsonElement problem = await SchoolWorld.SendAsync(layla, HttpMethod.Post, $"{GuardianPortal.Path}/close",
            new { noteAr = new string('ا', 501), noteEn = new string('a', 501) }, HttpStatusCode.BadRequest);
        Assert.Equal(["noteAr", "noteEn"], problem.GetProperty("errors").EnumerateArray().Select(e => Text(e, "field")).Order(StringComparer.Ordinal));
        Assert.False(Flag(await GuardianPortal.NoticeAsync(Factory), "isClosed"));

        await GuardianPortal.CloseAsync(layla, new string('ا', 500), new string('a', 500));
        problem = await GuardianPortal.SaveNoteAsync(layla, new string('ا', 501), new string('a', 501), HttpStatusCode.BadRequest);
        Assert.Equal(["noteAr", "noteEn"], problem.GetProperty("errors").EnumerateArray().Select(e => Text(e, "field")).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ClosingAndOpeningTwice_IsNoError_AndEachIsInTheAuditLogWithWhoAndWhen()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        HttpClient ahmed = await w.AhmedAsync();
        foreach (Func<Task> change in new Func<Task>[]
        {
            () => GuardianPortal.CloseAsync(layla), () => GuardianPortal.CloseAsync(ahmed), () => GuardianPortal.OpenAsync(ahmed), () => GuardianPortal.OpenAsync(layla),
        })
        {
            Factory.Clock.Advance(TimeSpan.FromSeconds(1));
            await change();
        }

        // The newest first.
        JsonElement[] rows = await AuditAsync(ahmed);
        Assert.Equal(["Opened", "Opened", "Closed", "Closed"], rows.Select(Change));
        Assert.Equal(["layla@masara.test", ApiFactory.Ahmed, ApiFactory.Ahmed, "layla@masara.test"], rows.Select(r => Text(r, "userEmail")!), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(4, rows.Select(r => Text(r, "timestamp")).Distinct().Count());
    }

    [Fact]
    public async Task AnotherNoteWhileItIsClosed_IsANoteThatChanged_AndNoSecondClosing()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        await GuardianPortal.CloseAsync(layla, null, "Back soon");
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(Flag(await GuardianPortal.CloseAsync(layla, null, "Back on Sunday"), "isClosed"));

        JsonElement[] rows = await AuditAsync(await w.AhmedAsync());
        Assert.Equal([("NoteChanged", "Back on Sunday"), ("Closed", "Back soon")], rows.Select(r => (Change(r), Text(r.GetProperty("newValues"), "NoteEn")!)));
    }

    [Fact]
    public async Task SavingTheNoteAlone_AfterSomebodyOpenedIt_IsRefused_AndItStaysOpen()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        Assert.Equal(GuardianPortal.NotClosed, Text(await GuardianPortal.SaveNoteAsync(layla, null, "Back soon", HttpStatusCode.Conflict), "code"));

        await GuardianPortal.CloseAsync(layla, null, "Back soon");
        await GuardianPortal.OpenAsync(await w.AhmedAsync());
        Assert.Equal(GuardianPortal.NotClosed, Text(await GuardianPortal.SaveNoteAsync(layla, null, "Back on Sunday", HttpStatusCode.Conflict), "code"));

        Assert.False(Flag(await GuardianPortal.NoticeAsync(Factory), "isClosed"));
        Assert.Equal(["Opened", "Closed"], (await AuditAsync(await w.AhmedAsync())).Select(Change));
    }

    [Fact]
    public async Task SavingTheNoteAlone_ChangesIt_AndAnUnchangedOneAddsNoRow()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        JsonElement closed = await GuardianPortal.CloseAsync(layla, null, "Back soon");
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));

        // By somebody else, who is not named as the one who changed it.
        JsonElement same = await GuardianPortal.SaveNoteAsync(await w.AhmedAsync(), " ", " Back soon ");
        Assert.Equal((Text(closed, "changedAt"), Text(closed, "changedByName")), (Text(same, "changedAt"), Text(same, "changedByName")));
        Assert.Single(await AuditAsync(await w.AhmedAsync()));

        JsonElement other = await GuardianPortal.SaveNoteAsync(layla, null, "Back on Sunday");
        Assert.Equal((true, "Back on Sunday"), (Flag(other, "isClosed"), Text(other, "noteEn")));
        Assert.Equal(["NoteChanged", "Closed"], (await AuditAsync(await w.AhmedAsync())).Select(Change));
    }

    [Fact]
    public async Task TheLastChangeWins_AlsoWhenTheClockOfItsHostIsBehind()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        await GuardianPortal.CloseAsync(layla);
        // As written by a host whose clock is an hour ahead.
        await Factory.ExecuteAsync("update configuration.guardian_portal_changes set \"ChangedAt\" = \"ChangedAt\" + interval '1 hour'");

        Assert.False(Flag(await GuardianPortal.OpenAsync(layla), "isClosed"));
        Assert.False(Flag(await GuardianPortal.NoticeAsync(Factory), "isClosed"));
    }

    [Fact]
    public async Task TwoPeopleAtOnce_BothSucceed_TheSecondOneApplies_AndBothAreInTheAuditLog()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        HttpClient ahmed = await w.AhmedAsync();
        for (int i = 1; i <= 5; i++)
        {
            HttpResponseMessage[] answers = await Task.WhenAll(
                layla.PostAsJsonAsync(TestApi.Url($"{GuardianPortal.Path}/close"), new { noteEn = "From Layla" }),
                ahmed.PostAsJsonAsync(TestApi.Url($"{GuardianPortal.Path}/open"), new { }));
            Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));

            string last = await Factory.ScalarAsync<string>("select \"Change\" from configuration.guardian_portal_changes order by \"Number\" desc limit 1");
            Assert.Equal(last != "Opened", Flag(await GuardianPortal.NoticeAsync(Factory), "isClosed"));
            Assert.Equal(2 * i, (await AuditAsync(ahmed)).Length);
        }
    }

    private static async Task<JsonElement[]> AuditAsync(HttpClient client) =>
        Items(await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/audit?module=configuration&entity=GuardianPortalChange", null, HttpStatusCode.OK));

    private static string Change(JsonElement row) => Text(row.GetProperty("newValues"), "Change")!;
}

/// <summary>The setting over HTTP, for whoever is signed in on the client.</summary>
internal static class GuardianPortal
{
    public const string Path = "/api/v1/configuration/guardian-portal";

    /// <summary>The code of every refusal while it is closed.</summary>
    public const string Closed = "identity.guardian_portal.closed";

    /// <summary>The code when a note alone is saved and nothing is closed.</summary>
    public const string NotClosed = "configuration.guardian_portal.not_closed";

    public static Task<JsonElement> ReadAsync(HttpClient client) => SchoolWorld.SendAsync(client, HttpMethod.Get, Path, null, HttpStatusCode.OK);

    public static Task<JsonElement> CloseAsync(HttpClient client, string? noteAr = null, string? noteEn = null) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Path}/close", new { noteAr, noteEn }, HttpStatusCode.OK);

    public static Task<JsonElement> SaveNoteAsync(HttpClient client, string? noteAr, string? noteEn, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"{Path}/note", new { noteAr, noteEn }, expected);

    public static Task<JsonElement> OpenAsync(HttpClient client) => SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Path}/open", null, HttpStatusCode.OK);

    /// <summary>What anyone is told without a sign-in.</summary>
    public static async Task<JsonElement> NoticeAsync(ApiFactory factory)
    {
        using HttpClient anyone = factory.CreateClient();
        return await SchoolWorld.SendAsync(anyone, HttpMethod.Get, $"{Path}/notice", null, HttpStatusCode.OK);
    }
}
