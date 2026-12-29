using System.Net;
using System.Text.Json;
using BuildingBlocks.Files;
using Integration.Tests.Conversations;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 90: the files of a session, those that it needs, and who adds, opens and removes them before it is signed.</summary>
public sealed class SessionFileTests(ApiFactory factory) : SessionFileTestBase(factory)
{
    private const string TooLarge = "iep.session_files.file_too_large";

    [Fact]
    public async Task AFileOfEachKind_IsAddedWithItsKind_AndOpened()
    {
        using Recording r = await RecordingAsync();
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_started", TryAddFileAsync(r.Mohamed, r.Sessions[0], "Photo"));
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));

        // As a phone names what its own apps recorded.
        (string Kind, TestFile File, string ContentType)[] sent =
        [
            ("Audio", TestFile.Of("New Recording 7.m4a", "\0\0\0\u001cftypM4A "u8), "audio/mp4"),
            ("Video", TestFile.Of("IMG_0042.MOV", "\0\0\0\u0014ftypqt  "u8), "video/quicktime"),
            ("Photo", TestFile.Image(), "image/png"),
            ("ReportFile", TestFile.Pdf(), "application/pdf"),
            ("ReportFile", WordFile(), OfficeContentSniffer.Docx),
            ("ReportFile", ExcelFile(), OfficeContentSniffer.Xlsx),
        ];
        foreach ((string kind, TestFile file, _) in sent)
        {
            session = await AddFileAsync(r.Mohamed, session, kind, file);
        }

        Assert.Equal(sent.Select(s => (s.Kind, s.File.Name, s.ContentType)), FilesIn(session).Select(f => (Text(f, "kind")!, Text(f, "fileName")!, Text(f, "contentType")!)));
        Assert.All(FilesIn(session), f => Assert.Equal((r.World.MohamedId, false, false), (Id(f.GetProperty("addedBy")), Is(f, "isAddedAfterSigning"), Is(f, "isShownToGuardian"))));
        foreach ((JsonElement added, (_, TestFile file, string contentType)) in FilesIn(session).Zip(sent))
        {
            using HttpResponseMessage opened = await TryOpenFileAsync(r.Mohamed, session, added);
            Assert.Equal((HttpStatusCode.OK, contentType, "attachment"),
                (opened.StatusCode, opened.Content.Headers.ContentType!.MediaType, opened.Content.Headers.ContentDisposition!.DispositionType));
            Assert.Equal(file.Content, await opened.Content.ReadAsByteArrayAsync());
        }

        // The version stays, so the page goes on saving while a file is on its way.
        await ReadAsync(TryRecordAsync(r.Mohamed, session, Record(), keepRunning: true, version: Version(await ReadSessionAsync(r.Mohamed, session))));
    }

    [Fact]
    public async Task AFileOfNoKind_OfAnotherKind_OrOfAFormatThatIsNotAccepted_IsRefused_AndNothingOfItStays()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        string[] before = Stored();

        await AssertInvalidAsync(TryAddFileAsync(r.Mohamed, session, null, TestFile.Image()), "kind");
        await AssertInvalidAsync(TryAddFileAsync(r.Mohamed, session, "Drawing", TestFile.Image()), "kind");
        (string Kind, TestFile File)[] refused =
        [
            ("Audio", TestFile.Video()), ("Video", TestFile.Audio()), ("Photo", TestFile.Pdf()), ("ReportFile", TestFile.Image()),
            ("ReportFile", MacroFile()), ("ReportFile", MacroFile("تقرير.docm")), ("ReportFile", TestFile.Of("old.doc", [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1])),
            ("ReportFile", TestFile.Of("report.pdf", "MZ"u8)), ("Photo", TestFile.Of("empty.png", [], 0)),
        ];
        foreach ((string kind, TestFile file) in refused)
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, WrongType, TryAddFileAsync(r.Mohamed, session, kind, file));
        }

        foreach ((string kind, TestFile file, long most) in new[]
        {
            ("Photo", TestFile.Image(5 * 1024 * 1024 + 1), 5L), ("ReportFile", TestFile.Pdf(10 * 1024 * 1024 + 1), 10L),
            ("Audio", TestFile.Audio(20 * 1024 * 1024 + 1), 20L), ("Video", TestFile.Video(50 * 1024 * 1024 + 1), 50L),
        })
        {
            JsonElement answer = await ReadAsync(TryAddFileAsync(r.Mohamed, session, kind, file), HttpStatusCode.BadRequest);
            Assert.Equal((TooLarge, most * 1024 * 1024), (Text(answer, "code"), answer.GetProperty("maxBytes").GetInt64()));
        }

        Assert.Empty(FilesIn(await ReadSessionAsync(r.Mohamed, session)));
        Assert.Equal(before, Stored());
    }

    /// <summary>The connection of a phone breaks off in the middle.</summary>
    [Fact]
    public async Task AnUploadThatBreaksOff_LeavesNoFile()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        string[] before = Stored();
        using MultipartFormDataContent form = new() { { new StringContent("Video"), "kind" }, { new StreamContent(new BrokenStream()), "file", "IMG_0042.MOV" } };

        try
        {
            using HttpResponseMessage answer = await r.Mohamed.PostAsync(TestApi.Url(SessionUrl(session, "/files")), form);
            Assert.False(answer.IsSuccessStatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            // Whether the client gets an answer at all is up to the moment at which it broke.
        }

        Assert.Empty(FilesIn(await ReadSessionAsync(r.Mohamed, session)));
        Assert.Equal(before, Stored());
    }

    /// <summary>The handler is done, and the database refuses what it wrote when it is committed.</summary>
    [Fact]
    public async Task AFile_WhoseRowIsNotCommitted_IsDeletedFromTheStorage()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        string[] before = Stored();
        await Factory.ExecuteAsync("""
            create function iep.no_new_file() returns trigger language plpgsql as $$ begin raise exception 'No new file.'; end $$;
            create constraint trigger no_new_file after insert on iep.iep_session_files deferrable initially deferred for each row execute function iep.no_new_file();
            """);
        try
        {
            using HttpResponseMessage answer = await TryAddFileAsync(r.Mohamed, session, "Photo");
            Assert.Equal(HttpStatusCode.InternalServerError, answer.StatusCode);
        }
        finally
        {
            await Factory.ExecuteAsync("drop trigger no_new_file on iep.iep_session_files; drop function iep.no_new_file()");
        }

        // It goes with the end of the request, which can come a moment after the answer.
        for (int i = 0; i < 100 && Stored().Length > before.Length; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(before, Stored());
        Assert.Empty(FilesIn(await ReadSessionAsync(r.Mohamed, session)));

        // What is committed stays.
        session = await AddFileAsync(r.Mohamed, session, "Photo");
        (await TryOpenFileAsync(r.Mohamed, session, FilesIn(session)[0])).EnsureSuccessStatusCode();
    }

    /// <summary>The connection breaks while the database commits. A file without a row is a smaller harm than a row without its file.</summary>
    [Fact]
    public async Task AFile_StaysInTheStorage_WhenNobodyCanTellWhetherItsRowIsThere()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        int before = Stored().Length;
        await Factory.ExecuteAsync("""
            create function iep.break_off() returns trigger language plpgsql as $$ begin perform pg_terminate_backend(pg_backend_pid()); return null; end $$;
            create constraint trigger break_off after insert on iep.iep_session_files deferrable initially deferred for each row execute function iep.break_off();
            """);
        try
        {
            using HttpResponseMessage answer = await TryAddFileAsync(r.Mohamed, session, "Photo");
            Assert.Equal(HttpStatusCode.InternalServerError, answer.StatusCode);
        }
        finally
        {
            await Factory.ExecuteAsync("drop trigger break_off on iep.iep_session_files; drop function iep.break_off()");
        }

        // The end of the request can come a moment after the answer.
        await Task.Delay(1000);
        Assert.Equal(before + 1, Stored().Length);
        Assert.Empty(FilesIn(await ReadSessionAsync(r.Mohamed, session)));
    }

    [Fact]
    public async Task ARequiredFile_IsMissing_UntilOneOfItsKindIsThere_AndSomebodyCompletesTheSession()
    {
        using Recording r = await RecordingAsync();
        Guid form = await FormAsync(r.World, "TWO-PHOTOS", ["Photo", "Photo", "Audio"]);
        await ReadAsync(TryPostAsync(r.Huda, r.Iep, "session-forms", new { sessionFormId = form }));
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        Assert.Equal(["Audio!", "Photo!", "Photo!"], RequiredIn(session).Order(StringComparer.Ordinal));

        // One of another kind does not do, and each needs a file of its own.
        await AddFileAsync(r.Mohamed, session, "Video");
        session = await AddFileAsync(r.Mohamed, session, "Photo");
        Assert.Equal(["Audio!", "Photo", "Photo!"], RequiredIn(session).Order(StringComparer.Ordinal));
        object record = Record(Score(Own(r.Iep, Looks), 5));
        JsonElement refused = await ReadAsync(TrySignSessionAsync(r.Mohamed, session, record), HttpStatusCode.Conflict);
        Assert.Equal((MissingCode, "File"), (Text(refused, "code"), Assert.Single(MissingIn(refused))));
        Assert.Equal(["Audio", "Photo"], Strings(refused, "files").Order(StringComparer.Ordinal));

        session = await ReadAsync(TrySignSessionAsync(r.Mohamed, session, record, finishLater: true));
        Assert.Equal(("Incomplete", "File"), (Text(session, "status"), Assert.Single(MissingIn(session))));
        await AddFileAsync(r.Mohamed, session, "Photo");
        session = await AddFileAsync(r.Mohamed, session, "Audio");

        Assert.Equal("Incomplete", Text(session, "status"));
        Assert.Empty(MissingIn(session));
        Assert.Equal(["Audio", "Photo", "Photo"], RequiredIn(session).Order(StringComparer.Ordinal));
        Assert.Equal("Complete", Text(await ReadAsync(TryCompleteSessionAsync(r.Mohamed, session, Record())), "status"));
    }

    [Fact]
    public async Task ASupervisor_RequiresAFileInOneSession_AndTakesThatBack()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = r.Sessions[0];
        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryRequireFileAsync(reader, session, "Video"));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryRequireFileAsync(r.World.Omar, session, "Video"));
        await AssertInvalidAsync(TryRequireFileAsync(r.Huda, session, null), "fileKind");
        await AssertInvalidAsync(TryRequireFileAsync(r.Huda, session, "Drawing"), "fileKind");

        await ReadAsync(TryRequireFileAsync(r.Huda, session, "Video"));
        JsonElement read = await ReadAsync(TryRequireFileAsync(r.World.Layla, session, "ReportFile"));

        Assert.Equal(["Video!", "ReportFile!"], RequiredIn(read));
        Assert.Equal(["Video!", "ReportFile!"], RequiredIn(await ReadSessionAsync(r.Mohamed, session)));
        Assert.Empty(RequiredIn(await ReadSessionAsync(r.Mohamed, r.Sessions[1])));
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal("SessionFileRequired", Text(line, "kind"));
        Assert.Equal([("fileKind", null, "ReportFile")], ChangesOf(line));

        // It counts for the signature like those of a session form.
        await ReadAsync(TryStartAsync(r.Mohamed, session));
        await AddFileAsync(r.Mohamed, session, "ReportFile", WordFile());
        object record = Record(Score(Own(r.Iep, Looks), 5));
        Assert.Equal("Incomplete", Text(await ReadAsync(TrySignSessionAsync(r.Mohamed, session, record, finishLater: true)), "status"));
        string required = SessionUrl(session, $"/required-files/{Id(read.GetProperty("requiredFiles")[0])}");
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, SendVersionedAsync(r.Mohamed, HttpMethod.Delete, required, null, null));
        read = await ReadAsync(SendVersionedAsync(r.Huda, HttpMethod.Delete, required, null, null));
        Assert.Equal(("Incomplete", 0), (Text(read, "status"), MissingIn(read).Length));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.session_files.required_not_found", SendVersionedAsync(r.Huda, HttpMethod.Delete, required, null, null));

        // A Complete one had all that it needed.
        await ReadAsync(TryCompleteSessionAsync(r.Mohamed, session, Record()));
        await AssertRefusedAsync(HttpStatusCode.Conflict, IsComplete, TryRequireFileAsync(r.Huda, session, "Audio"));
    }

    [Fact]
    public async Task BeforeTheSignature_WhoAddedAFileRemovesIt_WithoutATrace_AndOnlyTheirOwn()
    {
        using Recording r = await RecordingAsync();
        string[] before = Stored();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AddFileAsync(r.Mohamed, session, "Photo");
        session = await AddFileAsync(r.Huda, session, "Audio");
        (JsonElement his, JsonElement hers) = (FilesIn(session)[0], FilesIn(session)[1]);
        int lines = (await HistoryAsync(r.Huda, r.Iep)).Length;

        await AssertRefusedAsync(HttpStatusCode.Forbidden, FileNotYours, TryRemoveFileAsync(r.Mohamed, session, hers));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryRemoveFileAsync(r.Rami, session, his));
        JsonElement read = await ReadSessionAsync(r.Mohamed, session);
        Assert.Equal([(true, null), (false, null)], FilesIn(read).Select(f => (Is(f, "canRemove"), Text(f, "removalNeeds"))));

        read = await ReadAsync(TryRemoveFileAsync(r.Mohamed, session, his));

        Assert.Equal(["Audio"], FileKindsIn(read));
        Assert.Empty(RemovalsIn(read));
        await AssertGoneAsync(r.Mohamed, session, his);
        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, TryRemoveFileAsync(r.Mohamed, session, his));
        await ReadAsync(TryRemoveFileAsync(r.World.Layla, session, hers));
        Assert.Equal(before, Stored());
        Assert.Equal(lines, (await HistoryAsync(r.Huda, r.Iep)).Length);
    }

    [Fact]
    public async Task AColleague_SeesTheFilesOfASignedSession_AndChangesNothing_AndWhoOpensOneIsLogged()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);

        JsonElement read = await ReadSessionAsync(r.Rami, session);

        JsonElement file = Assert.Single(FilesIn(read));
        Assert.False(Is(file, "canRemove") || Is(file, "canShow") || Is(read, "canAddFile") || Is(read, "canRequireFile"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryAddFileAsync(r.Rami, session, "Photo"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryRemoveFileAsync(r.Rami, session, file, "سبب"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryOpenFileAsync(r.World.Omar, session, file));
        await AssertGoneAsync(r.Huda, r.Sessions[1], file);
        string log = $"/files/{Id(file)}/openings";
        Assert.Empty(await ListAsync(r.Huda, SessionUrl(session, log)));

        (await TryOpenFileAsync(r.Rami, session, file)).EnsureSuccessStatusCode();
        (await TryOpenFileAsync(r.Huda, session, file)).EnsureSuccessStatusCode();

        Assert.Equal(["huda", "rami"], (await ListAsync(r.Huda, SessionUrl(session, log))).Select(o => NameOf(o.GetProperty("openedBy"))!).Order(StringComparer.Ordinal));
        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, r.Rami.GetAsync(TestApi.Url(SessionUrl(session, log))));
    }

    [Fact]
    public async Task AfterTheSignature_AFileIsAddedWithoutApproval_AndIsMarked()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await CompleteWithFileAsync(r);

        JsonElement read = await AddFileAsync(r.Mohamed, session, "Audio");

        Assert.Equal(("Complete", Version(session)), (Text(read, "status"), Version(read)));
        Assert.Equal([("Photo", false), ("Audio", true)], FilesIn(read).Select(f => (Text(f, "kind")!, Is(f, "isAddedAfterSigning"))));
        Assert.Empty(RemovalsIn(read));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFile_AndTheSignatureAtOnce_CountInTheirOrder(bool fileFirst)
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryRequireFileAsync(r.Huda, r.Sessions[0], "Photo"));
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        Func<Task<HttpResponseMessage>> add = () => TryAddFileAsync(r.Mohamed, session, "Photo");
        Func<Task<HttpResponseMessage>> sign = () => TrySignSessionAsync(r.Mohamed, session, Record(Score(Own(r.Iep, Looks), 5)), finishLater: true);

        foreach (HttpResponseMessage answer in await InTurnAsync(r.World, fileFirst ? [add, sign] : [sign, add]))
        {
            await ReadAsync(Task.FromResult(answer));
        }

        JsonElement read = await ReadSessionAsync(r.Mohamed, session);
        Assert.Equal((fileFirst ? "Complete" : "Incomplete", !fileFirst), (Text(read, "status"), Is(Assert.Single(FilesIn(read)), "isAddedAfterSigning")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFile_AndTheUndoneStartAtOnce_NeverLeaveAPlannedSessionWithAFile(bool fileFirst)
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        Func<Task<HttpResponseMessage>> add = () => TryAddFileAsync(r.Mohamed, session, "Photo");
        Func<Task<HttpResponseMessage>> undo = () => TryUndoAsync(r.Mohamed, session);

        HttpResponseMessage[] answers = await InTurnAsync(r.World, fileFirst ? [add, undo] : [undo, add]);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, fileFirst ? "iep.sessions.has_record" : "iep.sessions.not_started", Task.FromResult(answers[1]));
        JsonElement read = await ReadSessionAsync(r.Mohamed, session);
        Assert.Equal((fileFirst ? "Draft" : "Planned", fileFirst ? 1 : 0), (Text(read, "status"), FilesIn(read).Length));
    }

    /// <summary>A session is not Complete while a file that a Supervisor requires is missing, and nothing is required of a Complete one.</summary>
    [Theory]
    [InlineData("sign", true)]
    [InlineData("sign", false)]
    [InlineData("complete", true)]
    [InlineData("complete", false)]
    public async Task ARequiredFile_AndTheLastStepAtOnce_CountInTheirOrder(string step, bool requiredFirst)
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        object record = Record(Score(Own(r.Iep, Looks), 5));
        if (step == "complete")
        {
            await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Record(), finishLater: true));
        }

        Func<Task<HttpResponseMessage>> require = () => TryRequireFileAsync(r.Huda, session, "Photo");
        Func<Task<HttpResponseMessage>> finish = () =>
            step == "sign" ? TrySignSessionAsync(r.Mohamed, session, record) : TryCompleteSessionAsync(r.Mohamed, session, record);

        HttpResponseMessage[] answers = await InTurnAsync(r.World, requiredFirst ? [require, finish] : [finish, require]);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, requiredFirst ? MissingCode : IsComplete, Task.FromResult(answers[1]));
        JsonElement read = await ReadSessionAsync(r.Mohamed, session);
        Assert.Equal(requiredFirst, Text(read, "status") != "Complete");
        Assert.Equal(requiredFirst ? 1 : 0, RequiredIn(read).Length);
    }

    /// <summary>Of masara_docs issue 106.</summary>
    [Fact]
    public async Task AFileOfAConversation_IsNeitherAFileOfASession_NorOfTheIep()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await CompleteWithFileAsync(r);
        const string conversations = "/api/v1/conversations";
        Guid question = Id(await SendAsync(
            father, HttpMethod.Post, $"{conversations}/questions", new { studentId = r.World.Student, title = "الواجبات", message = "كيف نساعده؟" }, HttpStatusCode.Created));
        await ConversationTestBase.WriteWithFilesAsync(father, question, "صورة", [TestFile.Of("من-البيت.png", TestApi.Png)]);

        List<string> read = [(await OnlyIepAsync(r.Huda, r.World.Student)).GetRawText()];
        foreach (JsonElement session in r.Sessions)
        {
            read.Add((await ReadSessionAsync(r.Huda, session)).GetRawText());
        }

        Assert.All(read, text => Assert.DoesNotContain("من-البيت", text, StringComparison.Ordinal));
        Assert.Single(FilesIn(await ReadSessionAsync(r.Huda, r.Sessions[0])));
    }

    /// <summary>Gives the start of a film and then fails.</summary>
    private sealed class BrokenStream : Stream
    {
        private int read;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (read > 0)
            {
                throw new IOException("The connection was lost.");
            }

            var film =TestFile.Of("IMG_0042.MOV", "\0\0\0\u0014ftypqt  "u8);
            read = Math.Min(count, film.Content.Length);
            film.Content.AsSpan(0, read).CopyTo(buffer.AsSpan(offset));
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
