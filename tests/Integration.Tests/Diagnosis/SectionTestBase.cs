using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>
/// What the tests of the diagnosis sections share (masara_docs issue 72): Salem has autism on file and a started educational
/// diagnosis. Speech and Psychology are offered for him and Vision is not. Mohamed is a specialist in Riyadh and Dammam.
/// </summary>
public abstract class SectionTestBase(ApiFactory factory) : DiagnosisTestBase(factory)
{
    protected const string Teacher = "teacher";
    protected const string Specialist = "specialist";
    protected const string Sections = $"{Diagnosis}/sections";
    protected const string NotFoundCode = "diagnosis.sections.not_found";
    protected const string NotYours = "diagnosis.sections.not_yours";
    protected const string SupervisorOnly = "diagnosis.sections.supervisor_only";
    protected const string NotOpen = "diagnosis.educational_diagnoses.not_open";
    protected const string IsSigned = "diagnosis.sections.signed";
    protected const string Conflict = "common.concurrency_conflict";
    protected const string ReturnReason = "أكمل الملاحظات عن النطق.";
    protected static readonly byte[] Pdf = "%PDF-1.7 made up"u8.ToArray();

    internal async Task<SectionWorld> SectionWorldAsync()
    {
        DiagnosisWorld w = await WorldAsync();
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        return new SectionWorld(w, await StartAsync(w.Huda, w.Student), await CreateSectionCatalogAsync(w),
            await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh), await Factory.UserIdAsync(ApiFactory.Mohamed));
    }

    /// <summary>A referral for the student, accepted: the educational diagnosis it started.</summary>
    protected static async Task<Guid> StartAsync(HttpClient supervisor, Guid student)
    {
        Guid referral = Id(await SendAsync(supervisor, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = student, report = "لا يتابع الدرس." }, HttpStatusCode.Created));
        return (await SendAsync(supervisor, HttpMethod.Post, $"{Diagnosis}/referrals/{referral}/accept", null, HttpStatusCode.OK))
            .GetProperty("educationalDiagnosisId").GetGuid();
    }

    /// <summary>
    /// Speech is linked to autism, Psychology is in the standard set, Vision is neither. Of Speech: EYE (rating) and WORDS
    /// (quantity) are in the standard set, NAME (yes or no) and EYE are linked to autism, HIDDEN is not offered.
    /// </summary>
    private static async Task<SectionCatalog> CreateSectionCatalogAsync(DiagnosisWorld w)
    {
        async Task<Guid> AddEntryAsync(string list, string code, object? attributes = null, Guid? parentId = null) =>
            Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/{list}",
                new { code, nameAr = $"مدخل {code}", nameEn = $"Entry {code}", parentId, attributes }, HttpStatusCode.Created));
        Task LinkAsync(Guid entry) => SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-diagnoses/{w.Catalog.Autism}/links/{entry}", null, HttpStatusCode.OK);
        Task StandardAsync(Guid entry) => SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{entry}", null, HttpStatusCode.NoContent);

        Guid speech = await AddEntryAsync("disciplines", "SPEECH");
        Guid psychology = await AddEntryAsync("disciplines", "PSYCH");
        Guid vision = await AddEntryAsync("disciplines", "VISION");
        Guid domain = await AddEntryAsync("domains", "COM");
        Guid area = await AddEntryAsync("skill-areas", "TALK", parentId: domain);
        Guid eye = await AddEntryAsync("skill-items", "EYE", new { type = "Rating", discipline = speech, ageFromMonths = 24, ageToMonths = 60 }, area);
        Guid words = await AddEntryAsync("skill-items", "WORDS",
            new { type = "Quantity", discipline = speech, unit = new { ar = "كلمة", en = "words" }, target = 20, direction = "HigherIsBetter" }, area);
        Guid name = await AddEntryAsync("skill-items", "NAME", new { type = "YesNo", discipline = speech }, area);
        Guid hidden = await AddEntryAsync("skill-items", "HIDDEN", new { type = "Rating", discipline = speech }, area);
        Guid focus = await AddEntryAsync("skill-items", "FOCUS", new { type = "Rating", discipline = psychology }, area);
        Guid articulation = await AddEntryAsync("tools", "ARTIC", new { discipline = speech });
        Guid notOffered = await AddEntryAsync("tools", "OTHER", new { discipline = speech });
        Guid iq = await AddEntryAsync("tools", "IQ", new { discipline = psychology });
        foreach (Guid entry in new[] { psychology, eye, words, focus, iq })
        {
            await StandardAsync(entry);
        }

        foreach (Guid entry in new[] { speech, eye, name, articulation })
        {
            await LinkAsync(entry);
        }

        return new SectionCatalog(speech, psychology, vision, area, eye, words, name, hidden, focus, articulation, notOffered, iq);
    }

    protected static string DiagnosisUrl(Guid id) => $"{Diagnosis}/educational-diagnoses/{id}";

    protected static string SectionUrl(Guid id) => $"{Sections}/{id}";

    protected static Task<JsonElement> GetAsync(HttpClient client, string url) => SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    /// <summary>The body of the answer, which must have this status.</summary>
    protected static async Task<JsonElement> ReadAsync(Task<HttpResponseMessage> request, HttpStatusCode expected = HttpStatusCode.OK)
    {
        HttpResponseMessage response = await request;
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode} {text}");
        return JsonElement.Parse(text);
    }

    protected static Task<HttpResponseMessage> TryPickAsync(HttpClient client, Guid diagnosis, Guid discipline, Guid? assignee, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{DiagnosisUrl(diagnosis)}/sections", new { disciplineId = discipline, assigneeId = assignee }, version);

    /// <summary>Picks the section and answers with its page.</summary>
    protected static async Task<JsonElement> PickAsync(HttpClient client, Guid diagnosis, Guid discipline, Guid? assignee = null)
    {
        JsonElement picked = await ReadAsync(TryPickAsync(client, diagnosis, discipline, assignee), HttpStatusCode.Created);
        Guid section = Id(picked.GetProperty("sections").EnumerateArray().Single(s => Id(s.GetProperty("discipline")) == discipline));
        return await GetAsync(client, SectionUrl(section));
    }

    protected static Task<HttpResponseMessage> TryAssignAsync(HttpClient client, Guid section, Guid? assignee, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{SectionUrl(section)}/assignee", new { assigneeId = assignee }, version);

    protected static Task<HttpResponseMessage> TrySignAsync(HttpClient client, Guid section, uint? version = null) =>
        TrySignWithAsync(client, section, [], version);

    protected static Task<HttpResponseMessage> TrySignWithAsync(HttpClient client, Guid section, object[]? proposals, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{SectionUrl(section)}/sign", new { proposals }, version);

    protected static Task<HttpResponseMessage> TryReturnAsync(HttpClient client, Guid section, string? reason = ReturnReason, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{SectionUrl(section)}/return", new { reason }, version);

    protected static Task<HttpResponseMessage> TryCancelAsync(HttpClient client, Guid diagnosis, string? reason = null, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{DiagnosisUrl(diagnosis)}/cancel", new { reason }, version);

    protected static Task<HttpResponseMessage> TryAddItemsAsync(HttpClient client, Guid section, params Guid[] skillItemIds) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{SectionUrl(section)}/items", new { skillItemIds }, null);

    protected static Task<HttpResponseMessage> TryRemoveItemAsync(HttpClient client, Guid section, Guid item) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{SectionUrl(section)}/items/{item}/remove", null, null);

    /// <summary>Saves the form, over the version the section has now when none is given. What is left out is empty; a tool is
    /// recorded without its scores being of interest.</summary>
    protected static async Task<HttpResponseMessage> TrySaveAsync(
        HttpClient client, Guid section, object[]? answers = null, object[]? tools = null, string? observations = null, string? strengths = null,
        string? needs = null, string? note = null, bool isNoteInternal = false, uint? version = null) =>
        await SendVersionedAsync(client, HttpMethod.Put, SectionUrl(section),
            new { observations, strengths, needs, note, isNoteInternal, tools = tools ?? [], answers = answers ?? [] },
            version ?? await VersionOfSectionAsync(client, section));

    /// <summary>The version a reader sees; one who cannot read it sends one that does not matter.</summary>
    private static async Task<uint> VersionOfSectionAsync(HttpClient client, Guid section)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(SectionUrl(section)));
        return response.StatusCode == HttpStatusCode.OK ? Version(await response.ReadAsync<JsonElement>()) : 1;
    }

    protected static object Answer(Guid itemId, object? rating = null, object? value = null, string? note = null, bool isNoteInternal = false) =>
        new { itemId, rating, value, note, isNoteInternal };

    protected static object Tool(Guid toolId, string appliedOn, params (string Name, string Value)[] scores) =>
        new { toolId, appliedOn, scores = scores.Select(s => new { name = s.Name, value = s.Value }).ToArray() };

    /// <summary>Puts the outside report. A null leaves that field out.</summary>
    protected static async Task<HttpResponseMessage> TryOutsideReportAsync(
        HttpClient client, Guid section, string? centreName, byte[]? content, string fileName = "centre.pdf", uint? version = null)
    {
        using MultipartFormDataContent form = [];
        form.Add(new StringContent("a form is never empty"), "note");
        if (centreName is not null)
        {
            form.Add(new StringContent(centreName), "centreName");
        }

        if (content is not null)
        {
            form.Add(new ByteArrayContent(content), "file", fileName);
        }

        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{SectionUrl(section)}/outside-report")) { Content = form };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await client.SendAsync(request);
    }

    // ---- checklists

    /// <summary>An item as the checklist form sends it, with its section in both languages.</summary>
    internal sealed record CheckItem(object Name, object Section, Guid SkillArea, string Type = "YesNo")
    {
        public Guid? Id { get; init; }
        public object? Unit { get; init; }
        public decimal? Target { get; init; }
        public string? Direction { get; init; }
        public int? AgeFromMonths { get; init; }
        public int? AgeToMonths { get; init; }
    }

    protected const string Checklists = $"{Catalog}/checklists";

    internal static CheckItem Item(string name, string section, Guid skillArea, int? from = null) =>
        new(new { ar = $"بند {name}", en = name }, new { ar = $"قسم {section}", en = section }, skillArea) { AgeFromMonths = from, AgeToMonths = from + 11 };

    internal static object Checklist(string code, Guid discipline, CheckItem[]? items, string? name = null) => new
    {
        code, nameAr = $"قائمة {name ?? code}", nameEn = name ?? $"Checklist {code}",
        attributes = new { discipline, masteryRule = new { percent = 80, sessions = 3, consecutive = true } }, items,
    };

    internal static async Task<Guid> CreateChecklistAsync(SectionWorld w, string code, Guid discipline, params CheckItem[] items) =>
        Id(await SendAsync(w.Layla, HttpMethod.Post, Checklists, Checklist(code, discipline, items), HttpStatusCode.Created));

    protected static Task<HttpResponseMessage> TryAddChecklistAsync(HttpClient client, JsonElement section, Guid? checklistId, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{SectionUrl(Id(section))}/checklists", new { checklistId }, version);

    protected static JsonElement ItemNamed(JsonElement section, string nameEn) => ItemsOf(section).Single(i => Text(i, "nameEn") == nameEn);

    protected static object YesNo(Guid itemId, string? answer, string? note = null) => new { itemId, answer, note, isNoteInternal = false };

    protected static JsonElement[] SectionsOf(JsonElement diagnosis) => [.. diagnosis.GetProperty("sections").EnumerateArray()];

    protected static JsonElement[] ItemsOf(JsonElement section) => [.. section.GetProperty("items").EnumerateArray()];

    protected static JsonElement ItemOf(JsonElement section, Guid skillItem) =>
        ItemsOf(section).Single(i => i.GetProperty("skillItemId").GetGuid() == skillItem);

    protected static bool Is(JsonElement element, string property) => element.GetProperty(property).GetBoolean();

    protected static bool IsNull(JsonElement element, string property) => element.GetProperty(property).ValueKind == JsonValueKind.Null;

    protected static string TeamOf(Guid student) => $"{Diagnosis}/students/{student}/care-team";

    protected static async Task<Guid[]> MembersAsync(HttpClient client, Guid student) =>
        [.. (await GetAsync(client, TeamOf(student))).GetProperty("members").EnumerateArray().Select(m => Id(m.GetProperty("user")))];

    protected static Task RemoveMemberAsync(HttpClient client, Guid student, Guid user) =>
        SendAsync(client, HttpMethod.Post, $"{TeamOf(student)}/{user}/remove", null, HttpStatusCode.OK);

    protected static async Task<JsonElement[]> ListAsync(HttpClient client, string url) => [.. (await GetAsync(client, url)).EnumerateArray()];

    protected static async Task<JsonElement[]> AuditAsync(HttpClient client, string entity, Guid? id = null) =>
        [.. (await GetAsync(client, $"/api/v1/audit?entity={entity}{(id is null ? string.Empty : $"&entityId={id}")}&pageSize=100"))
            .GetProperty("items").EnumerateArray()];

    /// <summary>The answer is <c>validation.failed</c> and names exactly these fields.</summary>
    protected static async Task AssertInvalidAsync(Task<HttpResponseMessage> request, params string[] fields)
    {
        JsonElement refused = await ReadAsync(request, HttpStatusCode.BadRequest);
        Assert.Equal("validation.failed", Text(refused, "code"));
        Assert.Equal(fields.Order(StringComparer.Ordinal),
            refused.GetProperty("errors").EnumerateArray().Select(e => Text(e, "field")!).Distinct().Order(StringComparer.Ordinal));
    }

    protected static void AssertNow(JsonElement element, string property) =>
        Assert.InRange(element.GetProperty(property).GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));

    /// <summary>A custom role of the branch with the permission to edit the items, given to the user by an administrator.</summary>
    protected static async Task GrantItemsEditAsync(HttpClient ahmed, Guid user, Guid branch)
    {
        Guid role = Id(await SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = "محرر البنود", nameEn = $"Item editor {user:N}"[..30], level = "branch", permissions = ItemsEdit }, HttpStatusCode.Created));
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, user, role, branch)).StatusCode);
    }

    protected static readonly string[] ItemsEdit = ["diagnosis.items.edit"];

    /// <summary>Mohamed's section of Speech with a weak point of each type: EYE, NAME and WORDS.</summary>
    internal static async Task<JsonElement> ThreeWeakPointsAsync(SectionWorld w)
    {
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        return await ReadAsync(TrySaveAsync(w.Mohamed, Id(section),
        [
            Answer(Id(ItemOf(section, w.Entries.Eye)), rating: 6), Answer(Id(ItemOf(section, w.Entries.Words)), value: 19), YesNo(Id(ItemOf(section, w.Entries.Name)), "No"),
        ]));
    }

    protected static object Propose(Guid itemId, string? decision, object? priority = null, string? note = null, bool isNoteInternal = false) =>
        new { itemId, decision, priority, note, isNoteInternal };

    protected static Task<HttpResponseMessage> TrySetLineAsync(HttpClient client, Guid diagnosis, object? line, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{DiagnosisUrl(diagnosis)}/weak-point-line", new { line }, version);

    protected Task<Guid> HudaIdAsync() => Factory.UserIdAsync("huda@masara.test");

    protected static async Task<HttpResponseMessage> TryConsentAsync(HttpClient client, Guid diagnosis)
    {
        using MultipartFormDataContent form = new() { { new StringContent("2026-10-01"), "consentDate" }, { new ByteArrayContent(Pdf), "file", "consent.pdf" } };
        return await client.PutAsync(TestApi.Url($"{DiagnosisUrl(diagnosis)}/consent"), form);
    }

    protected async Task DeliverAsync()
    {
        for (int i = 0; i < 20; i++)
        {
            await Factory.ProcessOutboxAsync();
            if (await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where processed_utc is null") == 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new InvalidOperationException("The outbox was not delivered.");
    }

    /// <summary>Sends the requests while the diagnosis is locked by someone else, and lets them all go once each one waits.</summary>
    protected async Task<HttpResponseMessage[]> SendTogetherAsync(Guid diagnosis, params Func<Task<HttpResponseMessage>>[] requests)
    {
        await using Npgsql.NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using Npgsql.NpgsqlTransaction holder = await connection.BeginTransactionAsync();
        await using (Npgsql.NpgsqlCommand hold = new("select 1 from diagnosis.educational_diagnoses where \"Id\" = @id for update", connection, holder))
        {
            hold.Parameters.AddWithValue("id", diagnosis);
            await hold.ExecuteNonQueryAsync();
        }

        Task<HttpResponseMessage>[] sending = [.. requests.Select(r => r())];
        for (int i = 0; await Factory.ScalarAsync<long>(
            "select count(distinct pid) from pg_locks where not granted") < requests.Length; i++)
        {
            Assert.True(i < 200, "The requests did not wait for the diagnosis.");
            await Task.Delay(50);
        }

        await holder.CommitAsync();
        return await Task.WhenAll(sending);
    }
}

/// <summary>Everyone and everything of the world of a started educational diagnosis. Dispose it to close the clients.</summary>
internal sealed record SectionWorld(DiagnosisWorld World, Guid Diagnosis, SectionCatalog Entries, HttpClient Mohamed, Guid MohamedId) : IDisposable
{
    public HttpClient Ahmed => World.Ahmed;

    public HttpClient Huda => World.Huda;

    public HttpClient Omar => World.Omar;

    public HttpClient Layla => World.Layla;

    public Guid Student => World.Student;

    public void Dispose()
    {
        World.Dispose();
        Mohamed.Dispose();
    }
}

internal sealed record SectionCatalog(
    Guid Speech, Guid Psychology, Guid Vision, Guid SkillArea, Guid Eye, Guid Words, Guid Name, Guid Hidden, Guid Focus, Guid Articulation,
    Guid ToolNotOffered, Guid Iq);
