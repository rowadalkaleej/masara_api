using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>What the tests of the sessions share. A test runs from Tuesday 15 January 2030 on, in a branch with school from Sunday to Thursday, and
/// <see cref="ActiveAsync"/> gives Salem an Active IEP of two weeks. Its grace period is 7 days, so 4 February is the last day that a session can
/// have.</summary>
public abstract class SessionTestBase(ApiFactory factory) : ClassTestBase(factory)
{
    protected const string SessionNotFound = "iep.sessions.not_found";
    protected const string RemovesDays = "iep.sessions.removes_days";
    protected const string Today = "2030-01-15";
    protected const string Wednesday = "2030-01-16";
    protected const string Thursday = "2030-01-17";
    protected const string NextSunday = "2030-01-20";
    protected const string End = "2030-01-28";

    internal async Task<SectionWorld> TuesdayAsync()
    {
        MoveToDate(Today, 10);
        return await SectionWorldAsync();
    }

    /// <summary>The IEP once Huda activated it, with SPEECH by Mohamed twice a week for 45 minutes: four sessions until <see cref="End"/>.</summary>
    internal static async Task<JsonElement> ActivateSpeechAsync(SectionWorld w, JsonElement draft, string end = End, int sessionsPerWeek = 2)
    {
        Guid speech = await ServiceAsync(w, "SPEECH");
        await AddSessionAsync(w.Huda, draft, Session(speech, w.MohamedId, sessionsPerWeek: sessionsPerWeek));
        return await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, draft), end));
    }

    internal async Task<JsonElement> ActiveAsync(SectionWorld w, string end = End, int sessionsPerWeek = 2) =>
        await ActivateSpeechAsync(w, await DraftAsync(w), end, sessionsPerWeek);

    /// <summary>To Jeddah, where Omar is the Supervisor. In the database: the school year of the tests is about the real date, and not about 2030.</summary>
    internal Task MoveBranchAsync(SectionWorld w) =>
        Factory.ExecuteAsync("update students.students set \"BranchId\" = @jeddah where \"Id\" = @student", ("jeddah", Jeddah), ("student", w.Student));

    // ---- the requests

    protected static string SessionsUrl(JsonElement iep, string? week = null) => $"{IepUrl(Id(iep))}/sessions{(week is null ? "" : $"?week={week}")}";

    protected static string UndatedUrl(JsonElement iep, JsonElement service, string paging = "?pageSize=100") =>
        $"{IepUrl(Id(iep))}/{UrlOf(service, "/sessions/undated")}{paging}";

    protected static Task<JsonElement> WeekAsync(HttpClient client, JsonElement iep, string? week = null) => GetAsync(client, SessionsUrl(iep, week));

    protected static string PlannedDateUrl(Guid session) => $"/api/v1/iep/sessions/{session}/planned-date";

    protected static Task<HttpResponseMessage> TryPlanAsync(HttpClient client, JsonElement session, string? day, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, PlannedDateUrl(Id(session)), new { plannedDate = day }, version);

    protected static Task<HttpResponseMessage> TryAddExtraAsync(HttpClient client, JsonElement iep, JsonElement service, uint? version = null) =>
        TryPostAsync(client, iep, UrlOf(service, "/sessions"), null, version);

    protected static Task<HttpResponseMessage> TryTotalAsync(HttpClient client, JsonElement iep, JsonElement service, int? total, params string[] confirmedDays) =>
        TryPutAsync(client, iep, UrlOf(service, "/total"), new { totalSessions = total, confirmedDays });

    // ---- reading them

    /// <summary>Every session of the service by number, those with a day in the first weeks of the IEP included.</summary>
    protected static async Task<JsonElement[]> SessionsOfAsync(HttpClient client, JsonElement iep, JsonElement service)
    {
        List<JsonElement> found = [.. await ItemsAsync(client, UndatedUrl(iep, service))];
        foreach (string week in new[] { "2030-01-15", "2030-01-22", "2030-01-29", "2030-02-05" })
        {
            found.AddRange(OnDays(await WeekAsync(client, iep, week)).Select(s => s.Session).Where(s => s.GetProperty("sessionServiceId").GetGuid() == Id(service)));
        }

        return [.. found.DistinctBy(Id).OrderBy(NumberIn)];
    }

    /// <summary>The number of each with its day, and with its status when it is not Planned: "1 2@2030-01-16 3:Complete".</summary>
    protected static async Task<string> LineOfAsync(HttpClient client, JsonElement iep, JsonElement service) => string.Join(' ',
        (await SessionsOfAsync(client, iep, service)).Select(s =>
            $"{NumberIn(s)}{(Text(s, "plannedDate") is { } day ? $"@{day}" : "")}{(Text(s, "status") is "Planned" ? "" : $":{Text(s, "status")}")}"));

    protected static int NumberIn(JsonElement session) => session.GetProperty("number").GetInt32();

    protected static (string? Date, JsonElement Session)[] OnDays(JsonElement week) =>
        [.. week.GetProperty("days").EnumerateArray().SelectMany(d => d.GetProperty("sessions").EnumerateArray().Select(s => (Text(d, "date"), s)))];

    protected static JsonElement[] ServicesIn(JsonElement week) => [.. week.GetProperty("services").EnumerateArray()];

    /// <summary>How many there are, with a day and without one.</summary>
    protected static (int All, int WithDay, int WithoutDay) CountsOf(JsonElement service) =>
        (service.GetProperty("sessions").GetInt32(), service.GetProperty("withDay").GetInt32(), service.GetProperty("withoutDay").GetInt32());

    /// <summary>Gives the sessions with these numbers their days, one after the other.</summary>
    protected static async Task PlanAsync(HttpClient client, JsonElement iep, JsonElement service, params (int Number, string Day)[] days)
    {
        JsonElement[] sessions = await SessionsOfAsync(client, iep, service);
        foreach ((int number, string day) in days)
        {
            await ReadAsync(TryPlanAsync(client, sessions.Single(s => NumberIn(s) == number), day));
        }
    }

    /// <summary>No route records a session yet, so the status is set in the database.</summary>
    protected Task SetSessionStatusAsync(JsonElement service, int number, string status) => Factory.ExecuteAsync(
        "update iep.iep_sessions set \"Status\" = @status where \"SessionServiceId\" = @service and \"Number\" = @number",
        ("status", status), ("service", Id(service)), ("number", number));

    protected Task<long> CountSessionsAsync() => Factory.ScalarAsync<long>("select count(*) from iep.iep_sessions");

    protected static string[] DaysOf(JsonElement refusal) => Strings(refusal, "days");
}
