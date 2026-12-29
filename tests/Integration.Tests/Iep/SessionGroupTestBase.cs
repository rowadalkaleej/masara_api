using System.Text.Json;

namespace Integration.Tests.Iep;

/// <summary>What the tests of group sessions share. Mohamed gives SPEECH to Salem and to another student, for each four sessions of 45 minutes, and the service of
/// both is marked as group. A session is written with its number, and with a star when it is one of another student. Those of a group are joined: "1+1*".</summary>
public abstract class SessionGroupTestBase(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    protected const string AlreadyStarted = "iep.sessions.already_started";
    protected const string GroupNotFound = "iep.session_groups.not_found";
    protected const string MyToday = "/api/v1/iep/sessions/mine/today";
    protected const string MyWeek = "/api/v1/iep/sessions/mine/week";
    protected const string OthersIdNumber = "1800000002";

    internal async Task<GroupWorld> GroupWorldAsync()
    {
        Planned p = await PlannedAsync();
        await Factory.ExecuteAsync("update iep.iep_session_services set \"IsGroup\" = true where \"Id\" = @id", ("id", p.Service));
        return new GroupWorld(p, await AnotherAsync(p, OthersIdNumber));
    }

    internal async Task<GroupStudent> AnotherAsync(Planned p, string idNumber)
    {
        (Guid student, Guid copy, _) = await CopyForAnotherStudentAsync(p.World, p.Iep, idNumber);
        JsonElement iep = await GetAsync(p.Huda, IepUrl(copy));
        return new GroupStudent(student, iep, Assert.Single(SessionServices(iep)));
    }

    /// <summary>The first session of Salem and of the other student, on this day of an approved week and in one group. Salem's had the Room.</summary>
    /// <returns>The items of the week, Salem's first.</returns>
    internal async Task<(JsonElement Salems, JsonElement Others)> GroupedAsync(GroupWorld g, string day, Guid? room = null)
    {
        JsonElement salems = ItemOfEdit(await PlaceAsync(g.Huda, g.P.Service, day, room));
        JsonElement others = ItemOfEdit(await PlaceAsync(g.Huda, Id(g.Other.Service), day));
        await ReadAsync(TryJoinAsync(g.Huda, others, salems));
        JsonElement week = await ApproveWeekAsync(g.Huda, day);
        return (ItemIn(week, salems), ItemIn(week, others));
    }

    // ---- the requests

    protected string GroupUrl(JsonElement item) => ScheduleUrl($"/places/{SessionOf(item)}/group");

    protected Task<HttpResponseMessage> TryJoinAsync(HttpClient client, JsonElement item, JsonElement with, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Put, GroupUrl(item), new { withSessionId = SessionOf(with) }, version);

    protected Task<HttpResponseMessage> TryLeaveAsync(HttpClient client, JsonElement item, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Delete, GroupUrl(item), null, version);

    protected static string SessionGroupUrl(Guid group, string action = "") => $"/api/v1/iep/sessions/groups/{group}{action}";

    protected static Task<HttpResponseMessage> TryStartGroupAsync(HttpClient client, Guid group) =>
        SendVersionedAsync(client, HttpMethod.Post, SessionGroupUrl(group, "/start"), null, null);

    /// <summary>The session of an item, as the routes of one session take it.</summary>
    protected static Task<JsonElement> SessionOfItemAsync(HttpClient client, JsonElement item) => GetAsync(client, $"/api/v1/iep/sessions/{SessionOf(item)}");

    // ---- reading the answers

    protected static JsonElement ItemIn(JsonElement week, JsonElement item) => ItemsOfWeek(week).Single(i => SessionOf(i) == SessionOf(item));

    protected static Guid GroupOf(JsonElement item) => item.GetProperty("groupId").GetGuid();

    protected static string? RoomOf(JsonElement item) => IsNull(item, "room") ? null : Text(item.GetProperty("room"), "name");

    /// <summary>The groups of the week, or nothing: "1+1*".</summary>
    internal static string GroupsIn(JsonElement week, GroupWorld g) => string.Join(' ', ItemsOfWeek(week).Where(i => !IsNull(i, "groupId")).GroupBy(GroupOf)
        .Select(group => string.Join('+', group.OrderBy(i => i.GetProperty("studentId").GetGuid() != g.Salem).ThenBy(NumberIn)
            .Select(i => $"{NumberIn(i)}{(i.GetProperty("studentId").GetGuid() == g.Salem ? "" : "*")}"))).Order(StringComparer.Ordinal));

    internal async Task<string> GroupsAsync(GroupWorld g, string week = Wednesday) => GroupsIn(await ScheduleAsync(g.Huda, week), g);

    /// <summary>How many sessions and how many places say that they are in a group.</summary>
    protected async Task<(long Sessions, long Places)> StoredAsync() => (
        await Factory.ScalarAsync<long>("select count(*) from iep.iep_sessions where \"GroupId\" is not null"),
        await Factory.ScalarAsync<long>("select count(*) from iep.class_schedule_places where \"GroupId\" is not null"));

    protected static JsonElement[] ListIn(JsonElement of, string list) => [.. of.GetProperty(list).EnumerateArray()];

    /// <summary>The newest lines of the log by the kind, the session and its Room before and after, in the order of the students.</summary>
    internal async Task<string[]> LogAsync(GroupWorld g, int newest) =>
    [
        .. (await ChangesOfWeekAsync(g.Huda)).Take(newest).OrderBy(c => Id(c.GetProperty("student")) != g.Salem).Select(c =>
            $"{Text(c, "kind")} {NumberIn(c)}{(Id(c.GetProperty("student")) == g.Salem ? "" : "*")} "
            + $"{Text(c.GetProperty("before"), "room")}>{Text(c.GetProperty("after"), "room")}"),
    ];
}

/// <summary>A student of Mohamed's with a copy of Salem's IEP.</summary>
internal sealed record GroupStudent(Guid Id, JsonElement Iep, JsonElement Service);

/// <summary>Dispose it to close the clients.</summary>
internal sealed record GroupWorld(Planned P, GroupStudent Other) : IDisposable
{
    public HttpClient Huda => P.Huda;

    public HttpClient Mohamed => P.Mohamed;

    public Guid Salem => P.World.Student;

    public void Dispose() => P.Dispose();
}
