using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>The audit of a conversation: one entry for each edit, delete and hide, read by Supervisors and the
/// Organization Administrator, changed by nobody.</summary>
public sealed class ConversationAuditTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task EachEditDeleteAndHide_LeavesOneEntry_WithWhoWhenAndTheText()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid khaleds = Id(await WriteAsync(khaled, question, "نص أول"));
        Guid hinds = Id(await WriteAsync(await w.HindAsync(), question, "كلام مسيء"));
        Assert.Empty((await AuditAsync(await w.HudaAsync(), question)).EnumerateArray());
        DateTimeOffset before = DateTimeOffset.UtcNow.AddSeconds(-1);

        await EditAsync(khaled, question, khaleds, "نص ثان");
        await EditAsync(khaled, question, khaleds, "نص ثالث");
        await DeleteAsync(khaled, question, khaleds);
        await HideAsync(await w.HudaAsync(), question, hinds);
        // What is refused leaves nothing.
        await EditAsync(khaled, question, hinds, "تغيير", HttpStatusCode.Forbidden);
        await DeleteAsync(khaled, question, khaleds, HttpStatusCode.Conflict);

        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.LaylaAsync() })
        {
            JsonElement[] audit = [.. (await AuditAsync(supervisor, question)).EnumerateArray()];
            Assert.Equal(
            [
                ("Edited", khaleds, w.KhaledId, "نص أول", "نص ثان"),
                ("Edited", khaleds, w.KhaledId, "نص ثان", "نص ثالث"),
                ("Deleted", khaleds, w.KhaledId, "نص ثالث", null),
                ("Hidden", hinds, w.HudaId, "كلام مسيء", null),
            ], audit.Select(e => (Text(e, "action")!, e.GetProperty("messageId").GetGuid(), e.GetProperty("by").GetProperty("userId").GetGuid(),
                Text(e, "oldText")!, Text(e, "newText"))));
            Assert.Equal("huda", Text(audit[3].GetProperty("by"), "fullName"));
            Assert.All(audit, e => Assert.InRange(e.GetProperty("at").GetDateTimeOffset(), before, DateTimeOffset.UtcNow.AddSeconds(1)));
            Assert.All(audit, e => Assert.Equal(JsonValueKind.Null, e.GetProperty("reason").ValueKind));
        }
    }

    [Fact]
    public async Task TheAudit_IsReadInTheBranchByItsSupervisors_AndEverywhereByTheHeadSupervisor()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        JsonElement riyadh = await OpenQuestionAsync(khaled, w.Student, message: "نص الرياض");
        JsonElement jeddah = await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync(), message: "نص جدة");
        foreach (JsonElement question in new[] { riyadh, jeddah })
        {
            await DeleteAsync(khaled, Id(question), Id(Messages(question)[0]));
        }

        Assert.Equal(["نص الرياض"], await OldTextsAsync(await w.HudaAsync(), riyadh));
        Assert.Equal(["نص الرياض"], await OldTextsAsync(await w.OmarAsync(), riyadh));
        Assert.Equal(["نص جدة"], await OldTextsAsync(await w.ReemAsync(), jeddah));
        Assert.Equal(["نص الرياض"], await OldTextsAsync(await w.LaylaAsync(), riyadh));
        Assert.Equal(["نص جدة"], await OldTextsAsync(await w.LaylaAsync(), jeddah));
        await AuditAsync(await w.HudaAsync(), Id(jeddah), HttpStatusCode.NotFound);
        await AuditAsync(await w.ReemAsync(), Id(riyadh), HttpStatusCode.NotFound);

        static async Task<string[]> OldTextsAsync(HttpClient client, JsonElement question) =>
            [.. (await AuditAsync(client, Id(question))).EnumerateArray().Select(e => Text(e, "oldText")!)];
    }

    [Fact]
    public async Task TheOrganizationAdministrator_ReadsTheAuditOfAnyConversation_AndNothingElseOfIt()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient ahmed = await w.AhmedAsync();
        foreach ((Guid student, string text) in new[] { (w.Student, "نص الرياض"), (await w.AddKhaledsNephewInJeddahAsync(), "نص جدة") })
        {
            JsonElement question = await OpenQuestionAsync(khaled, student, message: text);
            Guid id = Id(question);
            Assert.Empty((await AuditAsync(ahmed, id)).EnumerateArray());
            await EditAsync(khaled, id, Id(Messages(question)[0]), "نص جديد");

            JsonElement entry = Assert.Single((await AuditAsync(ahmed, id)).EnumerateArray());
            Assert.Equal(("Edited", w.KhaledId, text, "نص جديد"),
                (Text(entry, "action")!, entry.GetProperty("by").GetProperty("userId").GetGuid(), Text(entry, "oldText")!, Text(entry, "newText")!));
            await ReadConversationAsync(ahmed, id, HttpStatusCode.NotFound);
        }

        await AuditAsync(ahmed, Guid.CreateVersion7(), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Guardians_AndThoseWhoTakeNoPart_DoNotReadTheAudit_AndOnlyGetTheCurrentVersion()
    {
        using ConversationWorld w = await WorldAsync();
        await w.AddStaffAsync("noura", "academic_coordinator", Riyadh);
        HttpClient khaled = await w.KhaledAsync();
        JsonElement question = await OpenQuestionAsync(khaled, w.Student, message: "نص قديم");
        Guid id = Id(question);
        await EditAsync(khaled, id, Id(Messages(question)[0]), "نص جديد");

        foreach (HttpClient guardian in new[] { khaled, await w.HindAsync() })
        {
            Assert.Equal("conversations.audit.not_allowed", Text(await AuditAsync(guardian, id, HttpStatusCode.Forbidden), "code"));
            Assert.Equal(["نص جديد"], Messages(await ReadConversationAsync(guardian, id)).Select(m => Text(m, "text")));
        }

        foreach (HttpClient outsider in new[]
        {
            await w.MaryamAsync(), await w.SaraAsync(), await w.CareTeamMemberAsync(), await w.StaffAsync("noura"), await w.ReemAsync(),
            await w.PlatformAdministratorAsync(),
        })
        {
            await AuditAsync(outsider, id, HttpStatusCode.NotFound);
            await ReadConversationAsync(outsider, id, HttpStatusCode.NotFound);
        }

        using HttpClient anonymous = Factory.CreateClient();
        await AuditAsync(anonymous, id, HttpStatusCode.Unauthorized);

        // Nor do the administrators find it in the shared audit log.
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.audit_logs where module = 'conversations'"));
    }

    [Fact]
    public async Task AnEntry_SaysWhenByTheClock_AndNamesTheFilesOfTheMessage()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        TestFile[] files = [TestFile.Pdf(), TestFile.Image()];
        JsonElement deleted = await WriteWithFilesAsync(await w.KhaledAsync(), question, null, files);
        JsonElement hidden = await WriteWithFilesAsync(await w.KhaledAsync(), question, "كلام مسيء", files);
        Guid plain = Id(await WriteAsync(await w.KhaledAsync(), question, "نص"));

        w.MoveOn(TimeSpan.FromDays(400));
        DateTimeOffset now = Factory.Clock.GetUtcNow();
        await DeleteAsync(await w.KhaledAsync(), question, Id(deleted));
        await HideAsync(await w.HudaAsync(), question, Id(hidden));
        await DeleteAsync(await w.KhaledAsync(), question, plain);

        JsonElement[] audit = [.. (await AuditAsync(await w.HudaAsync(), question)).EnumerateArray()];
        Assert.All(audit, e => Assert.InRange(e.GetProperty("at").GetDateTimeOffset(), now.AddSeconds(-1), now.AddMinutes(1)));
        Assert.Equal([Id(deleted), Id(hidden), plain], audit.Select(e => e.GetProperty("messageId").GetGuid()));
        Assert.Equal(["تقرير.pdf|واجب.png", "تقرير.pdf|واجب.png", ""],
            audit.Select(e => string.Join('|', e.GetProperty("fileNames").EnumerateArray().Select(n => n.GetString()))));

        // The names are all the audit gives: the files stay out of reach, also of those who read it.
        foreach (JsonElement attachment in Attachments(deleted).Concat(Attachments(hidden)))
        {
            Assert.Equal(HttpStatusCode.NotFound, (await OpenFileAsync(await w.HudaAsync(), question, Id(attachment))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await OpenFileAsync(await w.LaylaAsync(), question, Id(attachment))).StatusCode);
        }
    }

    [Fact]
    public async Task NoRoute_ErasesOrChanges_AnEntryAMessageAFileOrAConversation()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        JsonElement message = await WriteWithFilesAsync(khaled, question, "نص", [TestFile.Pdf()]);
        await EditAsync(khaled, question, Id(message), "نص جديد");
        Guid entry = Id((await AuditAsync(await w.HudaAsync(), question))[0]);
        string conversation = $"{Conversations}/{question}";

        foreach (HttpClient client in new[]
        {
            khaled, await w.HudaAsync(), await w.LaylaAsync(), await w.AhmedAsync(), await w.PlatformAdministratorAsync(),
        })
        {
            foreach (HttpMethod method in new[] { HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Post })
            {
                await AssertNoRouteAsync(client, method, $"{conversation}/audit");
                await AssertNoRouteAsync(client, method, $"{conversation}/audit/{entry}");
                await AssertNoRouteAsync(client, method, $"{conversation}/attachments/{Id(Attachments(message)[0])}");
            }

            await AssertNoRouteAsync(client, HttpMethod.Delete, conversation);
            await AssertNoRouteAsync(client, HttpMethod.Delete, $"{conversation}/messages");
            await AssertNoRouteAsync(client, HttpMethod.Delete, $"{conversation}/messages/{Id(message)}");
        }

        Assert.Single((await AuditAsync(await w.HudaAsync(), question)).EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(khaled, question, Id(Attachments(message)[0]))).StatusCode);

        static async Task AssertNoRouteAsync(HttpClient client, HttpMethod method, string url)
        {
            using HttpRequestMessage request = new(method, TestApi.Url(url));
            HttpResponseMessage response = await client.SendAsync(request);
            Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"{method} {url}: {(int)response.StatusCode}");
            // No handler answered: a refusal by one carries a code.
            Assert.Null(await response.CodeAsync());
        }
    }
}
