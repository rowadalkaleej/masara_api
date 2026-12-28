using System.Net;
using System.Text.Json;
using Integration.Tests.Erasure;
using Students.Contracts.Erasure;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 102: an updated version of a published progress report, and what each person sees of the versions.</summary>
public sealed class ReportVersionTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string Newer = "أسبوع أفضل مما كتبنا.";

    [Fact]
    public async Task ASupervisorPublishesAnUpdatedVersion_AndTheGuardiansReadOnlyThat_WithItsDay_AndAreToldThatItWasUpdated()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        using HttpClient sara = await SaraAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);
        await ReadAsync(TryNoteAsync(r.Mohamed, draft, Own(r.Iep, Looks), "TEAM-ONLY"));
        await ReadAsync(TryCommentAsync(r.Huda, draft, "أحسن سالم.", Own(r.Iep, Looks)));
        JsonElement first = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, draft, Letter))));
        Assert.Equal((1, true, true), (Number(first, "versionNumber"), Is(first, "canMakeNewVersion"), Is(first, "canWithdraw")));
        await DrainOutboxAsync();
        JsonElement before = await GetAsync(father, MyReport(r.World.Student, first));
        Assert.Equal(("OnDemand", true), (Text(before, "kind"), IsNull(before, "updatedOn")));
        Factory.Console.Clear();

        JsonElement next = await ReadAsync(TryNewVersionAsync(r.Huda, first), HttpStatusCode.Created);

        Assert.Equal(("Draft", "OnDemand", 2, Id(first)),
            (Text(next, "status"), Text(next, "kind"), Number(next, "versionNumber"), next.GetProperty("followsId").GetGuid()));
        Assert.Equal((Letter, Today, Today), (Text(ContentOf(next), "message"), Text(ContentOf(next), "firstDay"), Text(ContentOf(next), "lastDay")));
        JsonElement looks = ObjectiveIn(next, Looks);
        Assert.Equal(("أحسن سالم.", true), (Text(looks, "comment"), IsNull(looks, "note")));
        Assert.Equal(2, Number(Assert.Single(await ListAsync(r.Huda, ToPublish)), "versionNumber"));

        // Until it is published, only who reads a Draft learns of it.
        Assert.Equal([(2, "Draft"), (1, "Published")], VersionsOf(await GetAsync(r.Mohamed, ReportUrl(first))));
        Assert.Equal([(1, "Published")], VersionsOf(await GetAsync(sara, ReportUrl(first))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(father, MyReport(r.World.Student, next)));

        next = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, next, Newer))));
        await DrainOutboxAsync();

        Assert.Equal([(2, "Published"), (1, "Replaced")], VersionsOf(next));
        Assert.Equal(["ReportPublished", "ReportCommentChanged", "ReportNewVersion"], KindsOf(await HistoryAsync(r.Huda, r.Iep), 3));
        Assert.DoesNotContain(await HistoryAsync(sara, r.Iep), l => Text(l, "kind") == "ReportNewVersion");
        JsonElement old = await GetAsync(sara, ReportUrl(first));
        Assert.Equal(("Replaced", Letter), (Text(old, "status"), Text(ContentOf(old), "message")));
        Assert.Single(old.GetProperty("openings").EnumerateArray().ToArray());
        Assert.Empty(next.GetProperty("openings").EnumerateArray());

        // Both are told again, by a link alone, and what the Aunt was told of the old one is read.
        string link = $"/my-children/{r.World.Student}/iep/reports/{Id(next)}";
        foreach (HttpClient guardian in new[] { father, aunt })
        {
            JsonElement told = Assert.Single(await ToldAsync(guardian, UpdatedKey));
            Assert.Equal((link, true), (Text(told, "link"), IsNull(told, "readAt")));
            Assert.False(IsNull(Assert.Single(await ToldAsync(guardian, PublishedKey)), "readAt"));
            JsonElement unopened = Assert.Single(await ListAsync(guardian, Unopened));
            Assert.Equal((Id(next), "OnDemand", true), (unopened.GetProperty("reportId").GetGuid(), Text(unopened, "kind"), Is(unopened, "isUpdated")));
        }

        string[] sent = SentOutside();
        Assert.Equal(2, sent.Length);
        Assert.All(sent, line => Assert.EndsWith($"| مسارة | http://localhost:4200{link}", line.TrimEnd(), StringComparison.Ordinal));

        // The link of the old one leads to the new one, and nothing in it tells of versions.
        JsonElement read = await GetAsync(father, MyReport(r.World.Student, first));
        Assert.Equal((Id(next), Today, Newer), (Id(read), Text(read, "updatedOn"), Text(ContentOf(read), "message")));
        Assert.False(read.TryGetProperty("versions", out _));
        JsonElement listed = Assert.Single(await ListAsync(father, MyReports(r.World.Student)));
        Assert.Equal((Id(next), Today, true), (Id(listed), Text(listed, "updatedOn"), Is(listed, "isOpened")));
        Assert.Empty(await ListAsync(father, Unopened));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(father, ReportUrl(first)));
    }

    [Fact]
    public async Task OnlyASupervisorMakesOne_OfThePublishedOneThatIsLast_AndOfTwoAtOnceTheSecondIsLedToTheFirst()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient father = await FatherAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotLatestPublished, TryNewVersionAsync(r.Huda, draft));
        JsonElement first = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, draft, Letter))));

        foreach (HttpClient reader in new[] { r.Mohamed, sara })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryNewVersionAsync(reader, first));
            JsonElement read = await GetAsync(reader, ReportUrl(first));
            Assert.Equal((false, false), (Is(read, "canMakeNewVersion"), Is(read, "canWithdraw")));
        }

        foreach (HttpClient outsider in new[] { r.World.Omar, father })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryNewVersionAsync(outsider, first));
        }

        HttpResponseMessage[] answers = await InTurnAsync(
            r.World, () => TryNewVersionAsync(r.Huda, first), () => TryNewVersionAsync(r.World.Layla, first));

        JsonElement next = await ReadAsync(Task.FromResult(answers[0]), HttpStatusCode.Created);
        JsonElement refused = await ReadAsync(Task.FromResult(answers[1]), HttpStatusCode.Conflict);
        Assert.Equal(("iep.reports.new_version_exists", Id(next)), (Text(refused, "code"), refused.GetProperty("draftId").GetGuid()));
        Assert.False(Is(await GetAsync(r.Huda, ReportUrl(first)), "canMakeNewVersion"));

        // One that was discarded is not in the line, and makes room for another.
        await ReadAsync(TryDiscardAsync(r.Huda, next, "لا داعي."));
        Assert.Equal([(1, "Published")], VersionsOf(await GetAsync(r.Huda, ReportUrl(first))));
        next = await ReadAsync(TryNewVersionAsync(r.World.Layla, first), HttpStatusCode.Created);
        Assert.Equal(2, Number(next, "versionNumber"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryPublishAsync(r.Mohamed, next));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryPublishAsync(sara, next));
        await ReadAsync(TryPublishAsync(r.World.Layla, next));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotLatestPublished, TryNewVersionAsync(r.Huda, first));
    }

    [Fact]
    public async Task ASupervisorWithdrawsAReport_WithAReason_AndItLeavesTheGuardians_ButNotTheStaff()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement first = await PublishAsync(r.Huda, r.Iep);
        JsonElement report = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, first), HttpStatusCode.Created)));
        JsonElement waiting = await ReadAsync(TryNewVersionAsync(r.Huda, report), HttpStatusCode.Created);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await AssertInvalidAsync(TryWithdrawAsync(r.Huda, report, " "), "reason");
        await AssertInvalidAsync(TryWithdrawAsync(r.Huda, report, new string('a', 2001)), "reason");
        foreach (HttpClient reader in new[] { r.Mohamed, sara })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryWithdrawAsync(reader, report));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryWithdrawAsync(r.World.Omar, report));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryWithdrawAsync(father, report));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryWithdrawAsync(r.Huda, report, version: Version(report) + 1));

        JsonElement withdrawn = await ReadAsync(TryWithdrawAsync(r.World.Layla, report, " أُرسل بالخطأ. ", Version(report)));

        JsonElement how = withdrawn.GetProperty("withdrawn");
        Assert.Equal(("Withdrawn", "أُرسل بالخطأ.", "layla"), (Text(withdrawn, "status"), Text(how, "reason"), NameOf(how.GetProperty("by"))));
        Assert.Equal([(2, "Withdrawn"), (1, "Replaced")], VersionsOf(await GetAsync(sara, ReportUrl(report))));
        Assert.Equal(Letter, Text(ContentOf(await GetAsync(sara, ReportUrl(report))), "message"));
        JsonElement line = (await HistoryAsync(r.Mohamed, r.Iep)).Single(l => Text(l, "kind") == "ReportWithdrawn");
        Assert.Equal("layla", NameOf(line.GetProperty("by")));
        Assert.Equal([("reportPeriod", null, $"{Today}/{Today}"), ("reason", null, "أُرسل بالخطأ.")], ChangesOf(line));
        Assert.DoesNotContain(await HistoryAsync(sara, r.Iep), l => Text(l, "kind") is "ReportWithdrawn" or "ReportDiscardedBySystem");

        // The Draft that followed it goes with it, by nobody.
        JsonElement discarded = (await GetAsync(r.Huda, ReportUrl(waiting))).GetProperty("discarded");
        Assert.Equal(("ReportWithdrawn", true, true), (Text(discarded, "code"), IsNull(discarded, "reason"), IsNull(discarded, "by")));
        Assert.Empty(await ListAsync(r.Huda, ToPublish));
        line = (await HistoryAsync(r.Huda, r.Iep)).Single(l => Text(l, "kind") == "ReportDiscardedBySystem");
        Assert.True(IsNull(line, "by"));

        foreach (JsonElement version in new[] { first, report })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(father, MyReport(r.World.Student, version)));
        }

        Assert.Empty(await ListAsync(father, MyReports(r.World.Student)));
        Assert.Empty(await ListAsync(father, Unopened));
        await DrainOutboxAsync();
        JsonElement told = Assert.Single(await ToldAsync(father, "iep.report_withdrawn"));
        Assert.StartsWith($"/my-children/{r.World.Student}/iep#", Text(told, "link"), StringComparison.Ordinal);
        Assert.DoesNotContain("سالم", told.GetRawText(), StringComparison.Ordinal);
        Assert.Empty(SentOutside());
        foreach (string key in new[] { PublishedKey, UpdatedKey })
        {
            Assert.All(await ToldAsync(father, key), t => Assert.False(IsNull(t, "readAt")));
        }
    }

    [Fact]
    public async Task NoOtherMoveIsAllowed_FromAnyState()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement draft = await ReadAsync(TryCommentAsync(r.Huda, await CreateAsync(r.Huda, r.Iep), Letter));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotLatestPublished, TryWithdrawAsync(r.Huda, draft));
        JsonElement discarded = await ReadAsync(TryDiscardAsync(r.Huda, await CreateAsync(r.Huda, r.Iep), "لا داعي."));
        JsonElement published = await ReadAsync(TryPublishAsync(r.Huda, draft));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryDiscardAsync(r.Huda, published, "لا داعي."));
        JsonElement next = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, published), HttpStatusCode.Created)));
        await ReadAsync(TryWithdrawAsync(r.Huda, next));

        // A Discarded, a Replaced and a Withdrawn one are final.
        foreach (JsonElement final in new[] { discarded, published, next })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryPublishAsync(r.Huda, final));
            await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryDiscardAsync(r.Huda, final, "لا داعي."));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotLatestPublished, TryWithdrawAsync(r.Huda, final));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotLatestPublished, TryNewVersionAsync(r.Huda, final));
        }
    }

    [Fact]
    public async Task ASessionThatIsEnteredLate_OrAnAcceptedChange_LeavesThePublishedReport_AndTheStaffAreToldThatTheDataChanged()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        await ShowAsync(r.Huda, r.Iep, "Progress", "Services");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        string before = (await GetAsync(father, MyReport(r.World.Student, report))).GetRawText();

        // A note counts in no report, and neither does what the guardians are shown.
        JsonElement session = await ReadSessionAsync(r.Huda, r.Sessions[0]);
        await ReadAsync(TryChangeSessionAsync(r.Huda, session, RecordOf(Today, 40, "ملاحظة", null, Score(Own(r.Iep, Looks), 6))));
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[0], true));
        await ShowAsync(r.Huda, r.Iep, "Progress");
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(
            r.Mohamed, r.Sessions[0], RecordOf(Today, 40, "ملاحظة", null, Score(Own(r.Iep, Looks), 9))));
        await AssertChangedAsync(report, false);

        await ReadAsync(TryAcceptAsync(r.Huda, proposed, ChangesIn(proposed)[0]));

        await AssertChangedAsync(report, true);
        Assert.Equal(before, (await GetAsync(father, MyReport(r.World.Student, report))).GetRawText());

        // An updated version has it in, until the next session is entered.
        await ShowAsync(r.Huda, r.Iep, "Progress", "Services");
        JsonElement next = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, report), HttpStatusCode.Created)));
        Assert.Equal(9m, ValueOf(Skill(next, Looks).GetProperty("progress"), "now"));
        await AssertChangedAsync(next, false);
        await ReadAsync(TryEnterAsHeldAsync(r.Mohamed, r.Sessions[1]));
        await AssertChangedAsync(next, false);
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 7))));
        await AssertChangedAsync(next, true);
        await AssertChangedAsync(report, false);

        async Task AssertChangedAsync(JsonElement of, bool isChanged)
        {
            foreach (HttpClient reader in new[] { r.Huda, r.Mohamed, sara })
            {
                Assert.Equal(isChanged, Is(await GetAsync(reader, ReportUrl(of)), "dataChanged"));
                Assert.Equal(isChanged, Is((await ListAsync(reader, ReportsOf(r.Iep))).Single(l => Id(l) == Id(of)), "dataChanged"));
            }
        }
    }

    [Fact]
    public async Task AfterAMove_TheSupervisorsOfTheNewBranchReadTheReportsAndGoOn_AndThoseOfTheOldOneDoNot()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement first = await PublishAsync(r.Huda, r.Iep);
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);
        await MoveBranchAsync(r.World);

        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(r.Huda, ReportUrl(first)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryPublishAsync(r.Huda, draft));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryNewVersionAsync(r.Huda, first));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryWithdrawAsync(r.Huda, first));
        Assert.Empty(await ListAsync(r.Huda, ToPublish));

        HttpClient omar = r.World.Omar;
        Assert.Equal(2, (await ListAsync(omar, ReportsOf(r.Iep))).Length);
        Assert.Equal(Letter, Text(ContentOf(await GetAsync(omar, ReportUrl(first))), "message"));
        await ReadAsync(TryPublishAsync(omar, await ReadAsync(TryCommentAsync(omar, draft, Newer))));
        JsonElement next = await ReadAsync(TryPublishAsync(omar, await ReadAsync(TryNewVersionAsync(omar, first), HttpStatusCode.Created)));
        await ReadAsync(TryWithdrawAsync(omar, next));
    }

    [Fact]
    public async Task AnErasure_TakesEveryVersion_WithItsReasons()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement first = await PublishAsync(r.Huda, r.Iep);
        JsonElement next = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, first), HttpStatusCode.Created)));
        await ReadAsync(TryNewVersionAsync(r.Huda, next), HttpStatusCode.Created);
        await ReadAsync(TryWithdrawAsync(r.Huda, next));
        await DrainOutboxAsync();
        await WithdrawAsync(r.World.Ahmed, r.World.Student);

        await Factory.Services.EraseAsync(r.World.Student, ErasureParts.All);

        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.progress_reports"));
    }

    private static (int?, string?)[] VersionsOf(JsonElement report) =>
        [.. report.GetProperty("versions").EnumerateArray().Select(v => (Number(v, "versionNumber"), Text(v, "status")))];
}
