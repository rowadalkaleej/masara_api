using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 90: removing a file of a signed session, which a Supervisor decides on as on a proposed change. The file is then hidden, and stays for whoever
/// may change the IEP.</summary>
public sealed class SessionFileRemovalTests(ApiFactory factory) : SessionFileTestBase(factory)
{
    private const string NotWaiting = "iep.session_files.removal_not_waiting";
    private const string ProposedKey = "iep.file_removal_proposed";
    private const string AcceptedKey = "iep.file_removal_accepted";
    private const string RejectedKey = "iep.file_removal_rejected";

    [Fact]
    public async Task WhoAddedIt_ProposesItWithAReason_AndTheFileStays_UntilASupervisorAccepts()
    {
        using Recording r = await RecordingAsync();
        string[] before = Stored();
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = Assert.Single(FilesIn(session));
        Assert.Equal((true, "Decision"), (Is(file, "canRemove"), Text(file, "removalNeeds")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.session_files.reason_needed", TryRemoveFileAsync(r.Mohamed, session, file, " "));

        JsonElement proposed = await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, file, " ليست لهذا الطالب. "));

        Assert.False(Is(Assert.Single(FilesIn(proposed)), "canRemove"));
        JsonElement removal = Assert.Single(RemovalsIn(proposed));
        Assert.Equal(("Waiting", Id(file), "Photo", r.World.MohamedId, "ليست لهذا الطالب.", false), (Text(removal, "status"), removal.GetProperty("fileId").GetGuid(),
            Text(removal, "kind"), Id(removal.GetProperty("by")), Text(removal, "reason"), Is(removal, "canDecide")));
        Assert.Equal(HttpStatusCode.OK, (await TryOpenFileAsync(r.Rami, session, file)).StatusCode);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.session_files.removal_waiting", TryRemoveFileAsync(r.Mohamed, session, file, "سبب"));
        JsonElement waiting = Assert.Single((await WeekAsync(r.Huda, r.Iep)).GetProperty("waitingChanges").EnumerateArray().ToArray());
        Assert.Equal((Id(session), Id(removal), true), (waiting.GetProperty("sessionId").GetGuid(), waiting.GetProperty("changeId").GetGuid(), Is(waiting, "isOfFile")));
        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryAcceptRemovalAsync(reader, session, removal));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryRejectRemovalAsync(reader, session, removal));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryAcceptRemovalAsync(r.World.Omar, session, removal));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.session_files.removal_not_found", TryAcceptRemovalAsync(r.Huda, r.Sessions[1], removal));

        JsonElement accepted = await ReadAsync(TryAcceptRemovalAsync(r.Huda, session, removal));

        // It is hidden from the session, with its content kept.
        Assert.Equal("Complete", Text(accepted, "status"));
        Assert.Empty(FilesIn(accepted));
        removal = Assert.Single(RemovalsIn(accepted));
        Assert.Equal(("Accepted", Id(file), "Photo", "huda"),
            (Text(removal, "status"), removal.GetProperty("fileId").GetGuid(), Text(removal, "kind"), NameOf(removal.GetProperty("decidedBy"))));
        Assert.Single(Stored().Except(before));

        // Who opened it stays known, without its name.
        string log = SessionUrl(session, $"/files/{Id(file)}/openings");
        Assert.Equal("rami", NameOf(Assert.Single(await ListAsync(r.Huda, log)).GetProperty("openedBy")));
        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, r.Rami.GetAsync(TestApi.Url(log)));
        Assert.Equal($"{r.World.Student} {Id(session)} Photo", await Factory.ScalarAsync<string>(
            """select concat("StudentId", ' ', "SessionId", ' ', "Kind") from iep.iep_session_file_openings"""));
        JsonElement[] lines = await HistoryAsync(r.Huda, r.Iep);
        Assert.Equal(["SessionFileRemoved", "SessionFileRemovalProposed"], KindsOf(lines, 2));
        Assert.Equal([("fileKind", "Photo", null), ("reason", null, "ليست لهذا الطالب.")], ChangesOf(lines[0]));
        Assert.Equal("huda", NameOf(lines[0].GetProperty("by")));
        Assert.False(IsNull(lines[0], "at"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotWaiting, TryRejectRemovalAsync(r.Huda, session, removal));
    }

    [Fact]
    public async Task Rejected_TheFileStays_WithTheReason_AndCanBeProposedAgain()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        JsonElement removal = RemovalsIn(await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, file, "سبب")))[0];
        await AssertInvalidAsync(TryRejectRemovalAsync(r.Huda, session, removal, " "), "reason");

        JsonElement rejected = await ReadAsync(TryRejectRemovalAsync(r.World.Layla, session, removal));

        Assert.True(Is(await ReadSessionAsync(r.Mohamed, session), "canAddFile"));
        Assert.Equal(Id(file), Id(Assert.Single(FilesIn(rejected))));
        removal = Assert.Single(RemovalsIn(rejected));
        Assert.Equal(("Rejected", "layla", "الملف مهم."), (Text(removal, "status"), NameOf(removal.GetProperty("decidedBy")), Text(removal, "rejectReason")));
        Assert.Equal("SessionFileRemovalRejected", Text((await HistoryAsync(r.Huda, r.Iep))[0], "kind"));

        // Once more, and a Supervisor who removes it decides that by it. Both stay to be read, without the file.
        JsonElement again = RemovalsIn(await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, file, "سبب آخر")))[0];
        JsonElement gone = await ReadAsync(TryAcceptRemovalAsync(r.Huda, session, again));
        Assert.Empty(FilesIn(gone));
        Assert.Equal(["Accepted", "Rejected"], RemovalsIn(gone).Select(x => Text(x, "status")));
    }

    [Fact]
    public async Task ASupervisorWhoRemovesIt_WhileAProposalWaits_AcceptsThat()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, file, "سبب محمد"));

        // Huda is told before she decides. Nobody is told of what is decided already.
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, ProposedKey, waiting: 1, handled: 0);
        JsonElement seen = FilesIn(await ReadSessionAsync(r.Huda, session))[0];
        Assert.Equal((true, null), (Is(seen, "canRemove"), Text(seen, "removalNeeds")));

        JsonElement read = await ReadAsync(TryRemoveFileAsync(r.Huda, session, file));

        Assert.Empty(FilesIn(read));
        JsonElement removal = Assert.Single(RemovalsIn(read));
        Assert.Equal(("Accepted", "سبب محمد", "huda"), (Text(removal, "status"), Text(removal, "reason"), NameOf(removal.GetProperty("decidedBy"))));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(r.Mohamed, AcceptedKey));
        await AssertWaitingAsync(r.Huda, ProposedKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task ASupervisor_RemovesAFileAtOnce_WithAReason_WhoeverAddedIt()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(await ReadSessionAsync(r.Huda, session))[0];
        Assert.Equal("Reason", Text(file, "removalNeeds"));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.session_files.reason_needed", TryRemoveFileAsync(r.Huda, session, file));

        JsonElement read = await ReadAsync(TryRemoveFileAsync(r.Huda, session, file, "فيها طفل آخر"));

        Assert.Empty(FilesIn(read));
        Assert.Equal(("Applied", "huda", "Photo"), (Text(RemovalsIn(read)[0], "status"), NameOf(RemovalsIn(read)[0].GetProperty("by")), Text(RemovalsIn(read)[0], "kind")));
        Assert.Equal(Text(file, "fileName"), Text(RemovalsIn(read)[0], "fileName"));
        Assert.Equal("SessionFileRemoved", Text((await HistoryAsync(r.Huda, r.Iep))[0], "kind"));
    }

    [Fact]
    public async Task ARemovedFile_IsOpenedByWhoeverMayChangeTheIep_WhichIsLogged_AndByNobodyElse()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        byte[] content = await (await TryOpenFileAsync(r.Mohamed, session, file)).Content.ReadAsByteArrayAsync();
        JsonElement removal = RemovalsIn(await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, file, "سبب")))[0];
        Assert.True(IsNull(RemovalsIn(await ReadSessionAsync(r.Huda, session))[0], "fileName"));
        await ReadAsync(TryAcceptRemovalAsync(r.Huda, session, removal));

        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            Assert.Equal(Text(file, "fileName"), Text(Assert.Single(RemovalsIn(await ReadSessionAsync(supervisor, session))), "fileName"));
            using HttpResponseMessage opened = await TryOpenFileAsync(supervisor, session, file);
            Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
            Assert.Equal(content, await opened.Content.ReadAsByteArrayAsync());
        }

        JsonElement[] openings = await ListAsync(r.Huda, SessionUrl(session, $"/files/{Id(file)}/openings"));
        Assert.Equal(["layla", "huda", "Mohamed Al-Otaibi"], openings.Select(o => NameOf(o.GetProperty("openedBy"))));

        // The care team, also who added it, and the reading roles have the record as it was, without its name. Sara manages the branch.
        using HttpClient sara = await SaraAsync();
        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, r.World.Ahmed, sara })
        {
            Assert.True(IsNull(Assert.Single(RemovalsIn(await ReadSessionAsync(reader, session))), "fileName"));
            await AssertGoneAsync(reader, session, file);
        }

        foreach (HttpClient stranger in new[] { r.World.Omar, father })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryOpenFileAsync(stranger, session, file));
        }

        Assert.Equal(3, (await ListAsync(r.Huda, SessionUrl(session, $"/files/{Id(file)}/openings"))).Length);
    }

    [Fact]
    public async Task ARemovedFile_IsNotShownRemovedOrBroughtBackAgain()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        await ReadAsync(TryRemoveFileAsync(r.Huda, session, file, "سبب"));

        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, TryShowFileAsync(r.Huda, session, file));
        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, TryRemoveFileAsync(r.Huda, session, file, "سبب"));
        Assert.Single(RemovalsIn(await ReadSessionAsync(r.Huda, session)));
    }

    [Fact]
    public async Task ARemovedFile_IsNoLongerTheRequiredFileOfItsKind()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryRequireFileAsync(r.Huda, r.Sessions[0], "Photo"));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        JsonElement session = await AddFileAsync(r.Mohamed, r.Sessions[0], "Photo");
        session = await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Record(), finishLater: true));
        Assert.Equal(["Photo"], RequiredIn(session));

        session = await ReadAsync(TryRemoveFileAsync(r.Huda, session, FilesIn(session)[0], "سبب"));

        Assert.Equal(["Photo!"], RequiredIn(session));
        JsonElement refused = await ReadAsync(TryCompleteSessionAsync(r.Mohamed, session, Record(Score(Own(r.Iep, Looks), 5))), HttpStatusCode.Conflict);
        Assert.Equal(["Photo"], refused.GetProperty("files").EnumerateArray().Select(f => f.GetString()));
    }

    /// <summary>As the ones that were removed before the content was kept: there is a record, and nothing to open.</summary>
    [Fact]
    public async Task ARemovalWhoseFileIsGone_HasNoNameAndOpensNothing()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement file = FilesIn(session)[0];
        await ReadAsync(TryRemoveFileAsync(r.Huda, session, file, "سبب"));
        await Factory.ExecuteAsync("delete from iep.iep_session_files");

        Assert.True(IsNull(Assert.Single(RemovalsIn(await ReadSessionAsync(r.Huda, session))), "fileName"));
        await AssertGoneAsync(r.Huda, session, file);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OfTwoSupervisorsWhoDecideAtOnce_TheFirstOneCounts(bool acceptFirst)
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement removal = RemovalsIn(await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, FilesIn(session)[0], "سبب")))[0];
        Func<Task<HttpResponseMessage>> accept = () => TryAcceptRemovalAsync(r.Huda, session, removal);
        Func<Task<HttpResponseMessage>> reject = () => TryRejectRemovalAsync(r.World.Layla, session, removal);

        HttpResponseMessage[] answers = await InTurnAsync(r.World, acceptFirst ? [accept, reject] : [reject, accept]);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotWaiting, Task.FromResult(answers[1]));
        Assert.Equal(acceptFirst ? 0 : 1, FilesIn(await ReadSessionAsync(r.Huda, session)).Length);
    }

    [Fact]
    public async Task OfTwoProposalsAtOnce_OnlyOneWaits()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);
        Func<Task<HttpResponseMessage>> propose = () => TryRemoveFileAsync(r.Mohamed, session, FilesIn(session)[0], "سبب");

        HttpResponseMessage[] answers = await InTurnAsync(r.World, propose, propose);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.session_files.removal_waiting", Task.FromResult(answers[1]));
        Assert.Single(RemovalsIn(await ReadSessionAsync(r.Huda, session)));
    }

    [Fact]
    public async Task TheSupervisorsAreTold_UntilItIsDecided_AndThenWhoProposedIt()
    {
        using Recording r = await RecordingAsync();
        JsonElement first = await CompleteWithFileAsync(r);
        JsonElement second = await CompleteWithFileAsync(r, 1);
        JsonElement toAccept = RemovalsIn(await ReadAsync(TryRemoveFileAsync(r.Mohamed, first, FilesIn(first)[0], "سبب")))[0];
        JsonElement toReject = RemovalsIn(await ReadAsync(TryRemoveFileAsync(r.Mohamed, second, FilesIn(second)[0], "سبب")))[0];
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, ProposedKey, waiting: 2, handled: 0);

        await ReadAsync(TryAcceptRemovalAsync(r.Huda, first, toAccept));
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, ProposedKey, waiting: 1, handled: 1);
        Assert.Equal($"/iep/sessions/{Id(first)}", Text(Assert.Single(await ToldAsync(r.Mohamed, AcceptedKey)), "link"));

        await ReadAsync(TryRejectRemovalAsync(r.Huda, second, toReject, "السبب هنا."));
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, ProposedKey, waiting: 0, handled: 2);
        Assert.Contains("السبب هنا.", Text(Assert.Single(await ToldAsync(r.Mohamed, RejectedKey)), "bodyAr"), StringComparison.Ordinal);
        Assert.Empty(await ToldAsync(r.Rami, RejectedKey));
    }

    [Fact]
    public async Task AWaitingProposal_IsDecidedBeforeTheIepIsCompleted_AndACancelRejectsIt()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);
        JsonElement removal = RemovalsIn(await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, FilesIn(session)[0], "سبب")))[0];

        JsonElement refused = await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep), HttpStatusCode.Conflict);
        Assert.Equal("iep.completion.waiting", Text(refused, "code"));
        JsonElement waiting = Assert.Single(refused.GetProperty("waiting").EnumerateArray().ToArray());
        Assert.Equal(("SessionFileRemoval", Id(removal), Id(session)), (Text(waiting, "kind"), Id(waiting), waiting.GetProperty("sessionId").GetGuid()));

        await DrainOutboxAsync();
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        await DrainOutboxAsync();

        JsonElement read = await ReadSessionAsync(r.Huda, session);
        Assert.Equal(("Rejected", "IepEnded"), (Text(RemovalsIn(read)[0], "status"), Text(RemovalsIn(read)[0], "rejectCode")));
        Assert.False(Is(Assert.Single(FilesIn(read)), "canRemove") || Is(read, "canAddFile"));
        await AssertWaitingAsync(r.Huda, ProposedKey, waiting: 0, handled: 1);
        Assert.Contains("The IEP ended", Text(Assert.Single(await ToldAsync(r.Mohamed, RejectedKey)), "bodyEn"), StringComparison.Ordinal);
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep)).Single(l => Text(l, "kind") == "SessionFileRemovalRejected");
        Assert.Equal([("reasonCode", null, "IepEnded")], ChangesOf(line));
    }
}
