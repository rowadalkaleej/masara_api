using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>What the tests of "needs rescheduling" share. A session of the list is written with its number, its day and its reasons:
/// "1@2030-01-16 DayOff+StaffAbsent".</summary>
public abstract class ReschedulingTestBase(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    protected const string DayOffKey = "iep.day_off_sessions";
    protected const string AbsenceKey = "iep.absence_sessions";
    protected const string ReassignKey = "iep.sessions_to_reassign";
    protected const string WeekChangedKey = "iep.week_changed";
    protected const string OffDayKey = "iep.session_off_day";

    /// <summary>SPEECH with its first two sessions on Wednesday and Thursday of the approved week.</summary>
    internal async Task<Planned> ApprovedAsync()
    {
        Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Thursday);
        await ApproveWeekAsync(p.Huda);
        return p;
    }

    /// <summary>Rami, a teacher in Riyadh on the care team of Salem and of another student, to whom he gives SPEECH: four sessions of 45 minutes without a day. So his
    /// day can be full while that of Salem is not.</summary>
    internal async Task<(HttpClient Client, Guid Id, Guid Service)> RamiWithAnotherStudentAsync(Planned p)
    {
        HttpClient rami = await StaffAsync(p.World.Ahmed, "rami", Teacher, Riyadh);
        Guid id = await JoinCareTeamAsync(p.World.World, "rami@masara.test");
        (Guid student, _, Guid service) = await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await AddMemberAsync(p.Huda, student, id);
        await Factory.ExecuteAsync(
            """
            update iep.iep_session_services set "ProviderId" = @rami where "Id" = @service;
            update iep.iep_sessions set "ProviderId" = @rami, "PlannedDate" = null, "RoomId" = null, "DayOrder" = null where "SessionServiceId" = @service
            """,
            ("rami", id), ("service", service));
        return (rami, id, service);
    }

    protected Task<JsonElement[]> ToRescheduleAsync(HttpClient client, Guid? branch = null) => ListAsync(client, ScheduleUrl("/to-reschedule", branch));

    protected Task<JsonElement> ChoiceAsync(HttpClient client, JsonElement item, string? week = null) => GetAsync(client, ChoiceUrl(item, week));

    protected string ChoiceUrl(JsonElement item, string? week = null, Guid? branch = null) =>
        ScheduleUrl($"/to-reschedule/{SessionOf(item)}{(week is null ? "" : $"?week={week}")}", branch);

    protected async Task<string[]> WaitingAsync(HttpClient client, Guid? branch = null) => await WrittenAsync(await ToRescheduleAsync(client, branch));

    protected async Task<string[]> WrittenAsync(params JsonElement[] items)
    {
        List<string> lines = [];
        foreach (JsonElement item in items)
        {
            string reasons = string.Join('+', item.GetProperty("reasons").EnumerateArray().Select(r => Text(r, "code")));
            lines.Add($"{await NumberOfAsync(item)}@{Text(item, "day")} {reasons}");
        }

        return [.. lines];
    }

    protected Task<int> NumberOfAsync(JsonElement item) =>
        Factory.ScalarAsync<int>("select \"Number\" from iep.iep_sessions where \"Id\" = @id", ("id", SessionOf(item)));

    /// <summary>Another day for the session of the item, and who holds it on that day.</summary>
    protected static Task<HttpResponseMessage> TryPlanWithAsync(HttpClient client, JsonElement item, string day, Guid holder) =>
        SendVersionedAsync(client, HttpMethod.Put, PlannedDateUrl(SessionOf(item)), new { plannedDate = day, holderId = holder }, null);

    protected static Task<JsonElement> SessionAsync(HttpClient client, JsonElement item) => GetAsync(client, $"/api/v1/iep/sessions/{SessionOf(item)}");

    /// <summary>The session with this number of the service.</summary>
    internal static async Task<JsonElement> NumberedAsync(Planned p, int number) =>
        (await SessionsOfAsync(p.Huda, p.Iep, p.Speech)).Single(s => NumberIn(s) == number);

    internal static Task<HttpResponseMessage> TryProviderAsync(HttpClient client, Planned p, Guid provider) =>
        TryPutAsync(client, p.Iep, UrlOf(p.Speech, "/provider"), new { providerId = provider });

    /// <summary>The guardians read the sessions of the IEP from now on.</summary>
    internal static Task<JsonElement> ShowSessionsAsync(Planned p, bool shown = true) => ReadAsync(TryPutAsync(
        p.Huda, p.Iep, "guardian-view", new { guardianSees = shown ? [.. GoalsAndServices, "SessionDetailsAndNotes"] : GoalsAndServices }));
}
