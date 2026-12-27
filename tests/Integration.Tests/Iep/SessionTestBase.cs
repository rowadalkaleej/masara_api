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

    /// <summary>Another student of Mohamed's with a copy of the IEP, its service and its sessions. A second way through the diagnosis would tell the test
    /// nothing.</summary>
    internal async Task<(Guid Student, Guid Iep, Guid Service)> CopyForAnotherStudentAsync(SectionWorld w, JsonElement iep, string idNumber)
    {
        Guid student = await RegisterAsync(w.Ahmed, Riyadh, idNumber);
        await AddAsync(w.Huda, student, new { diagnosisId = w.World.Catalog.Autism });
        await AddMemberAsync(w.Huda, student, w.MohamedId);
        (Guid copy, Guid service) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Factory.ExecuteAsync(
            """
            insert into iep.ieps select r.* from iep.ieps i, jsonb_populate_record(i, jsonb_build_object('Id', @copy::text, 'StudentId', @student::text)) r
                where i."Id" = @iep;
            insert into iep.iep_session_services select r.* from iep.iep_session_services v,
                jsonb_populate_record(v, jsonb_build_object('Id', @service::text, 'IepId', @copy::text)) r where v."IepId" = @iep;
            insert into iep.iep_sessions select r.* from iep.iep_sessions s join iep.iep_session_services v on v."Id" = s."SessionServiceId",
                jsonb_populate_record(s, jsonb_build_object('Id', gen_random_uuid()::text, 'SessionServiceId', @service::text)) r where v."IepId" = @iep;
            """,
            ("copy", copy), ("student", student), ("service", service), ("iep", Id(iep)));
        return (student, copy, service);
    }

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

    /// <summary>For a test about every status. In the database, with what the status needs there.</summary>
    protected Task SetSessionStatusAsync(JsonElement service, int number, string status) => Factory.ExecuteAsync(
        """
        update iep.iep_sessions set "Status" = @status,
            "RecordedBy" = case when @status in ('Draft', 'Incomplete', 'Complete') then "ProviderId" end,
            "HeldDate" = case when @status = 'Complete' then date '2030-01-15' end,
            "ActualMinutes" = case when @status = 'Complete' then "Minutes" end,
            "SignedBy" = case when @status in ('Incomplete', 'Complete') then "ProviderId" end,
            "SignedAt" = case when @status in ('Incomplete', 'Complete') then now() end,
            "NotHeldReason" = case when @status = 'NotHeld' then 'StudentAbsent' end,
            "NotHeldBy" = case when @status = 'NotHeld' then "ProviderId" end,
            "NotHeldAt" = case when @status = 'NotHeld' then now() end
        where "SessionServiceId" = @service and "Number" = @number
        """,
        ("status", status), ("service", Id(service)), ("number", number));

    // ---- recording them

    /// <summary>One session; <paramref name="action"/> is what is done to it.</summary>
    protected static string SessionUrl(JsonElement session, string action = "") => $"/api/v1/iep/sessions/{Id(session)}{action}";

    protected static Task<JsonElement> ReadSessionAsync(HttpClient client, JsonElement session) => GetAsync(client, SessionUrl(session));

    protected static Task<HttpResponseMessage> TryStartAsync(HttpClient client, JsonElement session, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/start"), null, version);

    /// <summary>Enters it as already held: it does not run.</summary>
    protected static Task<HttpResponseMessage> TryEnterAsHeldAsync(HttpClient client, JsonElement session, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/start"), new { alreadyHeld = true }, version);

    /// <summary>Starts it and saves it for later, so that it is a Draft and keeps nobody from the next start.</summary>
    /// <param name="heldDate">Null for the first day of the tests.</param>
    protected static async Task<JsonElement> StartAndLeaveAsync(HttpClient client, JsonElement session, string? heldDate = null)
    {
        await ReadAsync(TryStartAsync(client, session));
        return await ReadAsync(TryRecordAsync(client, session, RecordOf(heldDate ?? Today, 45, null, null)));
    }

    protected static Task<HttpResponseMessage> TryUndoAsync(HttpClient client, JsonElement session, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/undo-start"), null, version);

    protected static Task<HttpResponseMessage> TryRecordAsync(
        HttpClient client, JsonElement session, object record, bool keepRunning = false, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, SessionUrl(session, "/record"), new { record, keepRunning }, version);

    protected static Task<HttpResponseMessage> TrySignSessionAsync(
        HttpClient client, JsonElement session, object record, bool finishLater = false, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/sign"), new { record, finishLater }, version);

    protected static Task<HttpResponseMessage> TryCompleteSessionAsync(HttpClient client, JsonElement session, object record, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/complete"), new { record }, version);

    // ---- around the record

    protected static Task<HttpResponseMessage> TryNotHeldAsync(
        HttpClient client, JsonElement session, string? reason = "StudentAbsent", string? text = null, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/not-held"), new { reason, text }, version);

    protected static Task<HttpResponseMessage> TrySetBackAsync(HttpClient client, JsonElement session, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/set-back"), null, version);

    protected static Task<HttpResponseMessage> TrySubstituteAsync(HttpClient client, JsonElement session, Guid? userId, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, SessionUrl(session, "/substitute"), new { userId }, version);

    protected static Task<HttpResponseMessage> TryChangeSessionAsync(
        HttpClient client, JsonElement session, object record, string? reason = "أُدخلت بالخطأ.", uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, "/changes"), new { record, reason }, version);

    protected static Task<HttpResponseMessage> TryAcceptAsync(HttpClient client, JsonElement session, JsonElement change, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, $"/changes/{Id(change)}/accept"), null, version);

    protected static Task<HttpResponseMessage> TryRejectAsync(
        HttpClient client, JsonElement session, JsonElement change, string? reason = "القيمة الأولى صحيحة.", uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionUrl(session, $"/changes/{Id(change)}/reject"), new { reason }, version);

    protected static Task<HttpResponseMessage> TryHideSessionAsync(HttpClient client, JsonElement session, bool? isHidden, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, SessionUrl(session, "/guardian-view"), new { isHidden }, version);

    /// <summary>The changes of the session, the newest first.</summary>
    protected static JsonElement[] ChangesIn(JsonElement session) => [.. session.GetProperty("changes").EnumerateArray()];

    /// <summary>Completes the IEP although it has Draft or Incomplete sessions.</summary>
    protected static Task<HttpResponseMessage> TryEndAnywayAsync(HttpClient client, JsonElement iep, bool endAnyway = true) =>
        TryPostAsync(client, iep, "complete", new { endAnyway });

    /// <summary>Held on the first day for 45 minutes, without notes.</summary>
    protected static object Record(params object[] results) => RecordOf(Today, 45, null, null, results);

    protected static object RecordOf(string? heldDate, int? actualMinutes, string? sessionNote, string? internalNote, params object[] results) =>
        new { heldDate, actualMinutes, sessionNote, internalNote, results };

    protected static object Score(JsonElement objective, int score, string? note = null) => new { objectiveId = Id(objective), score, note };

    /// <summary>The session with this number, once this person started it and signed it with a score of 5 for the objective of
    /// <see cref="IepTestBase.ReadyAsync"/>: it is Complete.</summary>
    internal static async Task<JsonElement> HoldAsync(HttpClient client, JsonElement iep, JsonElement service, int number)
    {
        JsonElement session = (await SessionsOfAsync(client, iep, service)).Single(s => NumberIn(s) == number);
        await ReadAsync(TryStartAsync(client, session));
        return await ReadAsync(TrySignSessionAsync(client, session, Record(Score(Own(iep, "Counts to ten"), 5))));
    }

    protected Task<long> CountSessionsAsync() => Factory.ScalarAsync<long>("select count(*) from iep.iep_sessions");

    protected static string[] DaysOf(JsonElement refusal) => Strings(refusal, "days");
}
