using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Integration.Tests.Conversations;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>What the tests of the session forms and the files of a session share. <see cref="AskedAsync"/> gives the recording a session form that asks two questions
/// before the session and two during or after it, one of each required, and that requires an audio file.</summary>
public abstract class SessionFileTestBase(ApiFactory factory) : SessionRecordTestBase(factory)
{
    protected const string FileNotFound = "iep.session_files.not_found";
    protected const string FileNotYours = "iep.session_files.not_yours";
    protected const string WrongType = "iep.session_files.file_type";
    protected const string SessionPart = "SessionDetailsAndNotes";

    /// <summary>The questions in English.</summary>
    protected const string Slept = "Did they sleep well?";
    protected const string Mood = "How is the mood?";
    protected const string Liked = "What did they like?";
    protected const string Tired = "When did they tire?";

    private const string Word = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private const string Excel = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    internal async Task<Recording> AskedAsync()
    {
        Recording r = await RecordingAsync();
        Guid form = await FormAsync(r.World, "SPEECH-FORM", ["Audio"], (Slept, "BeforeSession", true), (Mood, "BeforeSession", false), (Liked, "DuringOrAfterSession", true),
            (Tired, "DuringOrAfterSession", false));
        await ReadAsync(TryPostAsync(r.Huda, r.Iep, "session-forms", new { sessionFormId = form }));
        return r;
    }

    /// <summary>A form of Speech, which the IEP is offered.</summary>
    internal static Task<Guid> FormAsync(SectionWorld w, string code, string[] fileKinds, params (string Text, string Timing, bool Required)[] questions) =>
        EntryAsync(w, "session-forms", code, attributes: new
        {
            discipline = w.Entries.Speech,
            questions = questions.Select(q => new { text = new { ar = $"سؤال: {q.Text}", en = q.Text }, timing = q.Timing, required = q.Required }),
            requiredAttachments = fileKinds.Select(k => new { fileKind = k }),
        });

    // ---- the answers

    /// <summary>A record of 45 minutes on the first day with these answers, by the question in English.</summary>
    /// <param name="session">As it was read: it has the questions.</param>
    protected static object Answered(JsonElement session, (string Question, string? Answer)[] answers, params object[] results) => new
    {
        heldDate = Today, actualMinutes = 45, sessionNote = (string?)null, internalNote = (string?)null, results,
        answers = answers.Select(a => new { questionId = Id(QuestionIn(session, a.Question)), answer = a.Answer }),
    };

    protected static JsonElement[] QuestionsIn(JsonElement session) => [.. session.GetProperty("questions").EnumerateArray()];

    protected static JsonElement QuestionIn(JsonElement session, string text) => QuestionsIn(session).Single(q => Text(q.GetProperty("text"), "en") == text);

    /// <summary>What each question says, in the order in which they are asked: "Did they sleep well?=yes", with "!" for one that is missing.</summary>
    protected static string[] AnswersIn(JsonElement session) =>
        [.. QuestionsIn(session).Select(q => $"{Text(q.GetProperty("text"), "en")}={Text(q, "answer")}{(Is(q, "isMissing") ? "!" : "")}")];

    // ---- the files

    /// <summary>One that is accepted, for each kind.</summary>
    internal static TestFile FileOf(string kind) => kind switch
    {
        "Audio" => TestFile.Audio(), "Video" => TestFile.Video(), "Photo" => TestFile.Image(), _ => TestFile.Pdf(),
    };

    internal static TestFile WordFile(string name = "تقرير.docx") => new(name, Package($"{Word}.main+xml"));

    internal static TestFile ExcelFile(string name = "قياس.xlsx") => new(name, Package($"{Excel}.main+xml"));

    /// <summary>A Word document with macros, called by the name of one without.</summary>
    internal static TestFile MacroFile(string name = "تقرير.docx") => new(name, Package("application/vnd.ms-word.document.macroEnabled.main+xml"));

    internal static async Task<HttpResponseMessage> TryAddFileAsync(HttpClient client, JsonElement session, string? kind, TestFile? file = null)
    {
        TestFile sent = file ?? FileOf(kind!);
        using MultipartFormDataContent form = new() { { new ByteArrayContent(sent.Content), "file", sent.Name } };
        if (kind is not null)
        {
            form.Add(new StringContent(kind), "kind");
        }

        return await client.PostAsync(TestApi.Url(SessionUrl(session, "/files")), form);
    }

    /// <summary>The session once it has the file.</summary>
    internal static Task<JsonElement> AddFileAsync(HttpClient client, JsonElement session, string kind, TestFile? file = null) =>
        ReadAsync(TryAddFileAsync(client, session, kind, file));

    protected static JsonElement[] FilesIn(JsonElement session) => [.. session.GetProperty("files").EnumerateArray()];

    protected static string[] FileKindsIn(JsonElement session) => [.. FilesIn(session).Select(f => Text(f, "kind")!)];

    /// <summary>The files that the session needs: "Audio", with "!" for one that is missing.</summary>
    protected static string[] RequiredIn(JsonElement session) =>
        [.. session.GetProperty("requiredFiles").EnumerateArray().Select(f => $"{Text(f, "kind")}{(Is(f, "isMissing") ? "!" : "")}")];

    protected static JsonElement[] RemovalsIn(JsonElement session) => [.. session.GetProperty("fileRemovals").EnumerateArray()];

    protected static Task<HttpResponseMessage> TryOpenFileAsync(HttpClient client, JsonElement session, JsonElement file) =>
        client.GetAsync(TestApi.Url(SessionUrl(session, $"/files/{Id(file)}")));

    protected static Task<HttpResponseMessage> TryRemoveFileAsync(HttpClient client, JsonElement session, JsonElement file, string? reason = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, $"/files/{Id(file)}/remove"), new { reason }, null);

    protected static Task<HttpResponseMessage> TryAcceptRemovalAsync(HttpClient client, JsonElement session, JsonElement removal) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, $"/file-removals/{Id(removal)}/accept"), null, null);

    protected static Task<HttpResponseMessage> TryRejectRemovalAsync(HttpClient client, JsonElement session, JsonElement removal, string? reason = "الملف مهم.") =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, $"/file-removals/{Id(removal)}/reject"), new { reason }, null);

    protected static Task<HttpResponseMessage> TryShowFileAsync(HttpClient client, JsonElement session, JsonElement file, bool? isShown = true) =>
        SendVersionedAsync(client, HttpMethod.Put, SessionUrl(session, $"/files/{Id(file)}/guardian-view"), new { isShown }, null);

    protected static Task<HttpResponseMessage> TryRequireFileAsync(HttpClient client, JsonElement session, string? fileKind) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/required-files"), new { fileKind }, null);

    /// <summary>What the storage holds.</summary>
    protected string[] Stored() => Directory.Exists(Factory.FilesFolder) ? Directory.GetFiles(Factory.FilesFolder, "*", SearchOption.AllDirectories) : [];

    /// <summary>The first session with a file of this kind that Mohamed added, Complete.</summary>
    internal static async Task<JsonElement> CompleteWithFileAsync(Recording r, int index = 0, string kind = "Photo")
    {
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[index]));
        await AddFileAsync(r.Mohamed, r.Sessions[index], kind);
        return await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[index], Record(Score(Own(r.Iep, Looks), 5))));
    }

    protected static async Task AssertGoneAsync(HttpClient client, JsonElement session, JsonElement file) =>
        await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, TryOpenFileAsync(client, session, file));

    private static byte[] Package(string mainType)
    {
        using MemoryStream file = new();
        using (ZipArchive zip = new(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("[Content_Types].xml", $"""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Override PartName="/main.xml" ContentType="{mainType}"/></Types>""");
            Add("_rels/.rels",
                """<Relationships><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="main.xml"/></Relationships>""");
            Add("main.xml", "<main/>");

            void Add(string name, string text)
            {
                using Stream part = zip.CreateEntry(name).Open();
                part.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return file.ToArray();
    }
}
