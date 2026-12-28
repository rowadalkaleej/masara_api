using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>What the tests of the progress reports share, on the Active IEP of <see cref="SessionRecordTestBase"/>. Huda is the Supervisor in Riyadh and Omar the one
/// in Jeddah, Layla is the Head Supervisor, Sara manages Riyadh, and Mohamed and Rami are on Salem's care team. The Father and the Aunt are guardians with
/// access. A period is of one day, <see cref="SessionTestBase.Today"/>, when a test gives no other.</summary>
public abstract class ProgressReportTestBase(ApiFactory factory) : SessionRecordTestBase(factory)
{
    protected const string Reports = "/api/v1/iep/reports";
    protected const string ToPublish = $"{Reports}/to-publish";
    protected const string Unopened = "/api/v1/iep/my-children/reports/unopened";
    protected const string PublishedKey = "iep.report_published";
    protected const string UpdatedKey = "iep.report_updated";
    protected const string NotFound = "iep.reports.not_found";
    protected const string NotLatestPublished = "iep.reports.not_latest_published";
    protected const string DraftOnly = "iep.reports.draft_only";
    protected const string ContentChanged = "iep.reports.content_changed";
    protected const string Letter = "أسبوع جيد لسالم.";

    private const string AuntsPhone = "0505550702";

    protected static string ReportUrl(JsonElement report, string action = "") => $"{Reports}/{Id(report)}{action}";

    protected static string ReportsOf(JsonElement iep) => $"{IepUrl(Id(iep))}/reports";

    protected static string MyReports(Guid student) => $"/api/v1/iep/my-children/{student}/reports";

    protected static string MyReport(Guid student, JsonElement report) => $"{MyReports(student)}/{Id(report)}";

    protected static Task<HttpResponseMessage> TryGetAsync(HttpClient client, string url) => client.GetAsync(TestApi.Url(url));

    protected static Task<HttpResponseMessage> TryCreateAsync(HttpClient client, JsonElement iep, string? firstDay = Today, string? lastDay = Today) =>
        SendVersionedAsync(client, HttpMethod.Post, ReportsOf(iep), new { firstDay, lastDay }, null);

    protected static Task<JsonElement> CreateAsync(HttpClient client, JsonElement iep, string firstDay = Today, string lastDay = Today) =>
        ReadAsync(TryCreateAsync(client, iep, firstDay, lastDay), HttpStatusCode.Created);

    /// <param name="objective">Null for the overall comment.</param>
    protected static Task<HttpResponseMessage> TryCommentAsync(
        HttpClient client, JsonElement report, string? text, JsonElement? objective = null, uint? version = null) =>
        SendVersionedAsync(
            client, HttpMethod.Put, ReportUrl(report, objective is { } o ? $"/objectives/{Id(o)}/comment" : "/comment"), new { text }, version);

    protected static Task<HttpResponseMessage> TryNoteAsync(HttpClient client, JsonElement report, JsonElement objective, string? text, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, ReportUrl(report, $"/objectives/{Id(objective)}/note"), new { text }, version);

    /// <param name="read">The report as this person read it.</param>
    protected static Task<HttpResponseMessage> TryPublishAsync(HttpClient client, JsonElement read, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, ReportUrl(read, "/publish"), new { fingerprint = Text(read, "fingerprint") ?? "none" }, version);

    protected static Task<HttpResponseMessage> TryDiscardAsync(HttpClient client, JsonElement report, string? reason) =>
        SendVersionedAsync(client, HttpMethod.Post, ReportUrl(report, "/discard"), new { reason }, null);

    /// <param name="waiting">The Draft as "report to publish" lists it.</param>
    protected static Task<JsonElement> ReadDraftAsync(HttpClient client, JsonElement waiting) =>
        GetAsync(client, $"{Reports}/{waiting.GetProperty("reportId").GetGuid()}");

    protected static Task<HttpResponseMessage> TryNewVersionAsync(HttpClient client, JsonElement report) =>
        SendVersionedAsync(client, HttpMethod.Post, ReportUrl(report, "/new-version"), null, null);

    protected static Task<HttpResponseMessage> TryWithdrawAsync(HttpClient client, JsonElement report, string? reason = "أُرسل بالخطأ.", uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, ReportUrl(report, "/withdraw"), new { reason }, version);

    /// <summary>The report once this Supervisor made it, wrote <see cref="Letter"/> and published it.</summary>
    protected static async Task<JsonElement> PublishAsync(HttpClient supervisor, JsonElement iep, string firstDay = Today, string lastDay = Today)
    {
        JsonElement draft = await CreateAsync(supervisor, iep, firstDay, lastDay);
        return await ReadAsync(TryPublishAsync(supervisor, await ReadAsync(TryCommentAsync(supervisor, draft, Letter))));
    }

    /// <summary>What the guardians see of the IEP from now on.</summary>
    protected static Task ShowAsync(HttpClient supervisor, JsonElement iep, params string[] parts) =>
        ReadAsync(TryPutAsync(supervisor, iep, "guardian-view", new { guardianSees = parts }));

    /// <summary>The family role with "Look at him" for Looks.</summary>
    internal static async Task PractiseAsync(Recording r)
    {
        await ReadAsync(TryPostAsync(r.Huda, r.Iep, "sections", new { section = "FamilyRole" }));
        await ReadAsync(TryPostAsync(
            r.Huda, r.Iep, "family-role/practices", new { objectiveId = Id(Own(r.Iep, Looks)), instruction = new { ar = "انظروا إليه", en = "Look at him" } }));
    }

    protected static JsonElement ContentOf(JsonElement report) => report.GetProperty("content");

    /// <summary>The skill with this name, in the report of a guardian or of the staff.</summary>
    protected static JsonElement Skill(JsonElement report, string performance) =>
        ContentOf(report).GetProperty("skills").EnumerateArray().Single(s => Text(s.GetProperty("name"), "en") == performance);

    /// <summary>What the staff write on, whether the guardians see the skill or not.</summary>
    protected static JsonElement ObjectiveIn(JsonElement report, string performance) =>
        report.GetProperty("objectives").EnumerateArray().Single(o => Text(o.GetProperty("performance"), "en") == performance);

    /// <summary>"InProgress Progressing 3": where a skill stands, its word and its steps.</summary>
    protected static string StandingIn(JsonElement report, string performance)
    {
        JsonElement skill = Skill(report, performance);
        return skill.TryGetProperty("progress", out JsonElement p)
            ? $"{Text(skill, "status")} {Text(p, "word")} {(p.TryGetProperty("steps", out JsonElement steps) ? steps.GetInt32() : "-")}"
            : Text(skill, "status")!;
    }

    protected static decimal ValueOf(JsonElement progress, string result) => NumberOf(progress.GetProperty(result), "value")!.Value;

    protected Task<HttpClient> FatherAsync() => GuardianAsync(SalemsPhone);

    /// <summary>A second guardian of Salem with access, signed in.</summary>
    protected async Task<HttpClient> AuntAsync(HttpClient ahmed, Guid student)
    {
        await FamilyTests.AddGuardianAsync(
            ahmed, student, new { parent = FamilyTests.Father("1000000702", AuntsPhone, "aunt101@parents.test"), link = new { relation = "Aunt", hasAccess = true } });
        return await GuardianAsync(AuntsPhone);
    }

    /// <summary>What went out of the app.</summary>
    protected string[] SentOutside() => [.. Factory.Console.Lines.Where(l => l.Contains("[notifications:console]", StringComparison.Ordinal))];
}
