using System.Net;
using System.Text.Json;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;
using Students.Contracts.Enrolments;

namespace Integration.Tests.Iep;

/// <summary>What the tests of the Class Schedule share. It is Tuesday 15 January 2030, the week of Riyadh goes from Sunday the 13th to Thursday the 17th, and
/// Salem has four sessions of SPEECH of 45 minutes with Mohamed, two a week. A session is written with its number and its day, and with a star while only the
/// draft puts it there: "1@2030-01-16*".</summary>
public abstract class ClassScheduleTestBase(ApiFactory factory) : SessionRecordTestBase(factory)
{
    protected const string WeekOver = "iep.class_schedule.week_over";
    protected const string NotEmpty = "iep.class_schedule.not_empty";
    protected const string NothingToCopy = "iep.class_schedule.nothing_to_copy";
    protected const string DayPast = "iep.sessions.day_past";
    protected const string TeacherAbsent = "iep.sessions.teacher_absent";
    protected const string TeacherFull = "iep.sessions.teacher_full";
    protected const string StudentFull = "iep.sessions.student_full";
    protected const string RoomFull = "iep.sessions.room_full";
    protected const string RoomNotOffered = "iep.sessions.room_not_offered";
    protected const string NotPlanned = "iep.sessions.not_planned";
    protected const string HasProblems = "iep.class_schedule.has_problems";
    protected const string NotInTheWeek = "iep.class_schedule.session_not_found";
    protected const string ApprovedKey = "iep.class_schedule_approved";
    protected const string ChangedKey = "iep.class_schedule_changed";
    protected const string LastSunday = "2030-01-13";
    protected const string Yesterday = "2030-01-14";
    protected const string NextMonday = "2030-01-21";
    protected const string NextThursday = "2030-01-24";

    internal async Task<Planned> PlannedAsync()
    {
        SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        return new Planned(w, iep, Assert.Single(SessionServices(iep)));
    }

    /// <summary>Rami, a teacher in Riyadh, on the care team of Salem and with a service of his own: MOTOR, once a week for 45 minutes.</summary>
    internal async Task<(HttpClient Client, Guid Id, JsonElement Service)> RamiAsync(Planned p)
    {
        HttpClient rami = await StaffAsync(p.World.Ahmed, "rami", Teacher, Riyadh);
        Guid id = await JoinCareTeamAsync(p.World.World, "rami@masara.test");
        JsonElement iep = await AddSessionAsync(p.Huda, p.Iep, Session(await ServiceAsync(p.World, "MOTOR", sessionsPerWeek: 1), id));
        return (rami, id, SessionServices(iep).Single(s => Text(s.GetProperty("service"), "code") == "MOTOR"));
    }

    // ---- the requests

    protected string ScheduleUrl(string part = "", Guid? branch = null) => $"/api/v1/iep/branches/{branch ?? Riyadh}/class-schedule{part}";

    protected Task<JsonElement> ScheduleAsync(HttpClient client, string? week = null, Guid? branch = null) =>
        GetAsync(client, ScheduleUrl(week is null ? "" : $"?week={week}", branch));

    protected Task<HttpResponseMessage> TryPlaceAsync(
        HttpClient client, Guid service, string? day, Guid? room = null, string? priority = null, Guid? branch = null) =>
        SendVersionedAsync(client, HttpMethod.Post, ScheduleUrl("/places", branch), new { sessionServiceId = service, day, roomId = room, priority }, null);

    protected Task<JsonElement> PlaceAsync(HttpClient client, Guid service, string day, Guid? room = null, string? priority = null) =>
        ReadAsync(TryPlaceAsync(client, service, day, room, priority));

    /// <summary>Everything as it is on the item but for the day, and the Room and priority that are given.</summary>
    protected Task<HttpResponseMessage> TryChangeAsync(
        HttpClient client, JsonElement item, string? day, Guid? room = null, string? priority = "Normal", uint? version = null, Guid? branch = null) =>
        SendVersionedAsync(client, HttpMethod.Put, ScheduleUrl($"/places/{SessionOf(item)}", branch), new { day, roomId = room, priority }, version);

    protected Task<HttpResponseMessage> TryTakeOutAsync(HttpClient client, JsonElement item, uint? version = null, Guid? branch = null) =>
        SendVersionedAsync(client, HttpMethod.Delete, ScheduleUrl($"/places/{SessionOf(item)}", branch), null, version);

    protected Task<HttpResponseMessage> TryOrderAsync(HttpClient client, Guid teacher, string day, params Guid[] sessions) =>
        SendVersionedAsync(client, HttpMethod.Put, ScheduleUrl("/order"), new { teacherId = teacher, day, sessionIds = sessions }, null);

    protected Task<HttpResponseMessage> TryApproveWeekAsync(HttpClient client, string? week, uint? version = null, Guid? branch = null) =>
        SendVersionedAsync(client, HttpMethod.Post, ScheduleUrl($"/approve{(week is null ? "" : $"?week={week}")}", branch), null, version);

    /// <summary>Approves the week as it is now.</summary>
    protected async Task<JsonElement> ApproveWeekAsync(HttpClient client, string week = Wednesday) =>
        await ReadAsync(TryApproveWeekAsync(client, week, VersionOf(await ScheduleAsync(client, week))));

    protected Task<JsonElement[]> ToPlaceAsync(HttpClient client, string week = Wednesday) => ListAsync(client, ScheduleUrl($"/to-place?week={week}"));

    protected Task<HttpResponseMessage> TryFillAsync(HttpClient client, string? week) => TryPlanWeekAsync(client, "/fill", week);

    /// <summary>Copies the week before into this one.</summary>
    protected Task<HttpResponseMessage> TryCopyAsync(HttpClient client, string? week) => TryPlanWeekAsync(client, "/copy", week);

    protected Task<JsonElement[]> ChangesOfWeekAsync(HttpClient client, string week = Wednesday) => ItemsAsync(client, ScheduleUrl($"/changes?week={week}&pageSize=100"));

    /// <summary>Answers each once those before it wait for the lock of the branch, so they get it in this order.</summary>
    protected Task<HttpResponseMessage[]> InTurnInTheBranchAsync(params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.class_schedule", Riyadh))], requests);

    /// <summary>Answers it once another change is saved, which had the lock of the branch when it came.</summary>
    /// <param name="change">What the other one does, in SQL.</param>
    protected Task<HttpResponseMessage> AfterAnotherChangeInTheBranchAsync(
        string change, Func<Task<HttpResponseMessage>> request, params (string Name, object Value)[] with) =>
        Factory.SendWhileAnotherCommitsAsync(
            $"select pg_advisory_xact_lock(@key); {change}", [("key", AdvisoryLocks.Key("iep.class_schedule", Riyadh)), .. with], request);

    /// <summary>Delivers what waits in the outbox, for a test in which that has to wait for a lock.</summary>
    protected async Task<HttpResponseMessage> DeliverAsync()
    {
        await Factory.ProcessOutboxAsync();
        return new HttpResponseMessage(HttpStatusCode.OK);
    }

    // ---- reading the answers

    protected static JsonElement HeaderOf(JsonElement answer) => answer.GetProperty("schedule");

    protected static string? StateOfWeek(JsonElement answer) => Text(HeaderOf(answer), "state");

    /// <summary>Null when there is none.</summary>
    protected static string? NextStepOf(JsonElement answer) => Text(HeaderOf(answer), "nextStep");

    /// <summary>Null while the week has no Class Schedule.</summary>
    protected static uint? VersionOf(JsonElement answer) => IsNull(HeaderOf(answer), "version") ? null : Version(HeaderOf(answer));

    protected static JsonElement[] ItemsOfWeek(JsonElement week) => [.. week.GetProperty("items").EnumerateArray()];

    protected static JsonElement ItemOfEdit(JsonElement edit) => edit.GetProperty("item");

    protected static Guid SessionOf(JsonElement item) => item.GetProperty("sessionId").GetGuid();

    /// <summary>Every session of the week by number and day.</summary>
    protected static string LineOf(JsonElement week) => string.Join(
        ' ', ItemsOfWeek(week).OrderBy(NumberIn).ThenBy(i => Text(i, "day"), StringComparer.Ordinal).Select(i => $"{NumberIn(i)}@{Text(i, "day")}{(Is(i, "isDraft") ? "*" : "")}"));

    /// <summary>What each service of the student has left, by its code.</summary>
    protected static string LeftOf(JsonElement student) => string.Join(' ', student.GetProperty("services").EnumerateArray()
        .Select(s => $"{Text(s.GetProperty("service"), "code")}:{s.GetProperty("left").GetInt32()}"));

    protected static JsonElement StudentIn(JsonElement week, Guid student) => week.GetProperty("students").EnumerateArray().Single(s => Id(s) == student);

    /// <summary>How many sessions, how many minutes and whether the teacher is absent on this day.</summary>
    protected static (int Sessions, int Minutes, bool IsAbsent) DayOf(JsonElement answer, Guid teacher, string day)
    {
        JsonElement at = answer.GetProperty("teachers").EnumerateArray().Single(t => Id(t) == teacher).GetProperty("days").EnumerateArray()
            .Single(d => Text(d, "date") == day);
        return (at.GetProperty("sessions").GetInt32(), at.GetProperty("minutes").GetInt32(), Is(at, "isAbsent"));
    }

    protected static JsonElement ItemWith(JsonElement week, int number) => ItemsOfWeek(week).Single(i => NumberIn(i) == number);

    /// <summary>The numbers of the sessions on the teacher's day by their position, which counts from 1 without a gap: "3 1 2".</summary>
    protected static string OrderOf(JsonElement week, Guid teacher, string day)
    {
        JsonElement[] list = [.. ItemsOfWeek(week).Where(i => i.GetProperty("teacherId").GetGuid() == teacher && Text(i, "day") == day).OrderBy(i => Number(i, "position"))];
        Assert.Equal(Enumerable.Range(1, list.Length), list.Select(i => Number(i, "position")!.Value));
        return string.Join(' ', list.Select(NumberIn));
    }

    /// <summary>What the week refuses, by session number: "1:iep.sessions.day_off".</summary>
    protected static string[] ProblemsIn(JsonElement week) =>
        [.. ItemsOfWeek(week).Where(i => !IsNull(i, "problem")).OrderBy(NumberIn).Select(i => $"{NumberIn(i)}:{Text(i, "problem")}")];

    // ---- the branch

    /// <summary>What Students says of a move from Riyadh to Jeddah, once: the test moves the student in the database.</summary>
    protected async Task DeliverMoveAsync(Guid student)
    {
        StudentMoved moved = new(Guid.CreateVersion7(), Factory.Clock.GetUtcNow(), student, Guid.CreateVersion7(), Riyadh, Jeddah);
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        foreach (IIntegrationEventHandler<StudentMoved> handler in scope.ServiceProvider.GetServices<IIntegrationEventHandler<StudentMoved>>())
        {
            await handler.HandleAsync(moved, CancellationToken.None);
        }
    }

    protected Task SetLengthAsync(HttpClient supervisor, int minutes) => SchoolWorld.SetSchoolDayLengthAsync(supervisor, Riyadh, minutes);

    protected Task<Guid> RoomAsync(HttpClient supervisor, string name) => SchoolWorld.AddRoomAsync(supervisor, Riyadh, name);

    /// <summary>How many sessions a copy or a fill gave a day, and how many are still to place.</summary>
    protected static (int Placed, int NotPlaced) PlacedIn(JsonElement planned) =>
        (planned.GetProperty("placed").GetInt32(), planned.GetProperty("notPlaced").GetInt32());

    private Task<HttpResponseMessage> TryPlanWeekAsync(HttpClient client, string part, string? week) =>
        SendVersionedAsync(client, HttpMethod.Post, ScheduleUrl($"{part}{(week is null ? "" : $"?week={week}")}"), null, null);

    protected static async Task AssertRefusedAsync(string code, Task<HttpResponseMessage> request) => await AssertRefusedAsync(HttpStatusCode.BadRequest, code, request);
}

/// <summary>The world with Salem's Active IEP and its one service. Dispose it to close the clients.</summary>
internal sealed record Planned(SectionWorld World, JsonElement Iep, JsonElement Speech) : IDisposable
{
    public HttpClient Huda => World.Huda;

    public HttpClient Layla => World.Layla;

    public HttpClient Mohamed => World.Mohamed;

    public Guid MohamedId => World.MohamedId;

    /// <summary>The id of SPEECH on the IEP.</summary>
    public Guid Service => Speech.GetProperty("id").GetGuid();

    public void Dispose() => World.Dispose();
}
