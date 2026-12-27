using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 91: a session that did not take place, setting it back, and how it counts.</summary>
public sealed class NotHeldSessionTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string NotPlanned = "iep.sessions.not_planned";
    private const string NotMarked = "iep.sessions.not_marked_not_held";

    [Fact]
    public async Task TheProviderMarksTheirPlannedSession_WithAReasonAlone_AndItsDayStays()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        JsonElement planned = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        Assert.Equal((true, false), (Is(planned, "canMarkNotHeld"), Is(planned, "canSetBack")));

        JsonElement marked = await ReadAsync(TryNotHeldAsync(r.Mohamed, planned, "StaffAbsent", version: Version(planned)));

        Assert.Equal(("NotHeld", Wednesday), (Text(marked, "status"), Text(marked, "plannedDate")));
        JsonElement why = marked.GetProperty("notHeld");
        Assert.Equal(("StaffAbsent", null, r.World.MohamedId), (Text(why, "reason"), Text(why, "text"), Id(why.GetProperty("by"))));
        Assert.InRange(why.GetProperty("at").GetDateTimeOffset(), InRiyadh.AddMinutes(-5), InRiyadh);

        // It is no record: nobody signed it, and nothing of it is missing.
        Assert.True(IsNull(marked, "signedBy") && IsNull(marked, "heldDate") && IsNull(marked, "recordedBy") && IsNull(marked, "missing"));
        Assert.Equal((false, true, false), (Is(marked, "canMarkNotHeld"), Is(marked, "canSetBack"), Is(marked, "canStart")));
        Assert.NotEqual(Version(planned), Version(marked));
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal(("SessionNotHeld", r.World.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("status", "Planned", "NotHeld"), ("notHeldReason", null, "StaffAbsent")], ChangesOf(line));

        // The lists say why too, to every reader.
        JsonElement listed = Assert.Single(OnDays(await WeekAsync(r.Rami, r.Iep, Wednesday))).Session;
        Assert.Equal("StaffAbsent", Text(listed.GetProperty("notHeld"), "reason"));
        Assert.False(Is(listed, "canSetBack"));
    }

    [Fact]
    public async Task WithoutAReason_ItIsRefused_AndOnlyOtherTakesAText()
    {
        using Recording r = await RecordingAsync();
        foreach (string? reason in new[] { null, "", "IepEnded", "Holiday", "studentabsent", "0" })
        {
            await AssertInvalidAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0], reason), "reason");
        }

        await AssertInvalidAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0], "Other"), "text");
        await AssertInvalidAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0], "Other", "  "), "text");
        await AssertInvalidAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0], "Other", new string('س', 2001)), "text");
        await AssertInvalidAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0], "SchoolClosed", "عطلة"), "text");
        Assert.Equal("1 2 3 4", await LineOfAsync(r.Huda, r.Iep, r.Service));

        JsonElement marked = await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0], "Other", " انقطعت الكهرباء. "));
        Assert.Equal(("Other", "انقطعت الكهرباء."), (Text(marked.GetProperty("notHeld"), "reason"), Text(marked.GetProperty("notHeld"), "text")));
        Assert.Contains(("reason", null, "انقطعت الكهرباء."), ChangesOf((await HistoryAsync(r.Huda, r.Iep))[0]));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1], "SchoolClosed", " "));
    }

    [Fact]
    public async Task ASupervisorDoesItForAnySession_AndNobodyForThatOfAColleague()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient outsider = await StaffAsync(r.World.Ahmed, "outsider", Specialist, Riyadh);
        JsonElement marked = await ReadAsync(TryNotHeldAsync(r.Huda, r.Sessions[0]));
        Assert.Equal("huda", NameOf(marked.GetProperty("notHeld").GetProperty("by")));

        foreach (HttpClient reader in new[] { r.Rami, sara, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryNotHeldAsync(reader, r.Sessions[1]));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TrySetBackAsync(reader, r.Sessions[0]));
        }

        foreach (HttpClient stranger in new[] { r.World.Omar, outsider })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryNotHeldAsync(stranger, r.Sessions[1]));
            await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TrySetBackAsync(stranger, r.Sessions[0]));
        }

        // The Head Supervisor sets it back, and marks another one.
        await ReadAsync(TrySetBackAsync(r.World.Layla, r.Sessions[0]));
        await ReadAsync(TryNotHeldAsync(r.World.Layla, r.Sessions[1]));
        Assert.Equal("1 2:NotHeld 3 4", await LineOfAsync(r.Huda, r.Iep, r.Service));
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("Incomplete")]
    [InlineData("Complete")]
    [InlineData("NotHeld")]
    public async Task OnlyAPlannedSession_IsMarked_AndOnlyOneThatWasMarked_IsSetBack(string status)
    {
        using Recording r = await RecordingAsync();
        await SetSessionStatusAsync(r.Service, 1, status);

        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, TryNotHeldAsync(r.Mohamed, r.Sessions[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotMarked, TrySetBackAsync(r.Mohamed, r.Sessions[1]));
        if (status != "NotHeld")
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotMarked, TrySetBackAsync(r.Mohamed, r.Sessions[0]));
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryNotHeldAsync(r.Mohamed, r.Sessions[1], version: Version(r.Sessions[1]) + 1));
    }

    [Fact]
    public async Task SetBack_ItIsPlannedAsBefore_AndFollowsItsServiceAgain()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, Thursday));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0], "Other", "نص"));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service), Session(Id(r.Service.GetProperty("service")), null, "Individual", 2, 60)));
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId }));
        MoveToDate(Thursday, 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient rami = await LaterAsync("rami");
        Assert.Equal(r.World.MohamedId, Id((await ReadSessionAsync(mohamed, r.Sessions[1])).GetProperty("provider")));

        JsonElement passed = await ReadAsync(TrySetBackAsync(mohamed, r.Sessions[0]));
        JsonElement ofToday = await ReadAsync(TrySetBackAsync(mohamed, r.Sessions[1]));

        // He can have held the one of yesterday, and so it needs recording. That of today goes to who gives the service now.
        Assert.Equal(("Planned", Wednesday, 60, true), (Text(passed, "status"), Text(passed, "plannedDate"), Number(passed, "minutes"), Is(passed, "needsRecording")));
        Assert.True(IsNull(passed, "notHeld"));
        Assert.Equal((r.World.MohamedId, r.RamiId), (Id(passed.GetProperty("provider")), Id(ofToday.GetProperty("provider"))));
        JsonElement line = (await HistoryAsync(mohamed, r.Iep))[1];
        Assert.Equal("SessionSetBack", Text(line, "kind"));
        Assert.Equal([("status", "NotHeld", "Planned")], ChangesOf(line));
        await ReadAsync(TryStartAsync(rami, r.Sessions[1]));
    }

    [Fact]
    public async Task ItCountsInTheTotal_AndIsNoneOfThoseHeld()
    {
        using Recording r = await RecordingAsync();
        await CompleteAsync(r, 0);
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[2]));

        // Held 1 of 4. A Draft is not held yet.
        JsonElement service = Assert.Single(ServicesIn(await WeekAsync(r.Rami, r.Iep)));
        Assert.Equal((1, 4, 4), (Number(service, "held"), Number(service, "total"), Number(service, "sessions")));

        // A lower total never takes it, and it is one of those that a total by hand has to leave room for.
        await ReadAsync(TryTotalAsync(r.Huda, r.Iep, r.Service, 3));
        Assert.Equal("1:Complete 2:NotHeld 3:Draft", await LineOfAsync(r.Huda, r.Iep, r.Service));
        JsonElement refused = await ReadAsync(TryTotalAsync(r.Huda, r.Iep, r.Service, 2), HttpStatusCode.Conflict);
        Assert.Equal(("iep.sessions.total_below_recorded", 3), (Text(refused, "code"), Number(refused, "recorded")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStart_AndNotHeldAtOnce_DoOneOfTheTwo(bool startFirst)
    {
        using Recording r = await RecordingAsync();
        Func<Task<HttpResponseMessage>> start = () => TryStartAsync(r.Mohamed, r.Sessions[0]);
        Func<Task<HttpResponseMessage>> notHeld = () => TryNotHeldAsync(r.Huda, r.Sessions[0]);

        HttpResponseMessage[] answers = await InTurnAsync(r.World, startFirst ? [start, notHeld] : [notHeld, start]);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, startFirst ? NotPlanned : "iep.sessions.already_started", Task.FromResult(answers[1]));
        Assert.Equal(startFirst ? "1:Draft 2 3 4" : "1:NotHeld 2 3 4", await LineOfAsync(r.Huda, r.Iep, r.Service));
    }

    [Fact]
    public async Task TheDatabase_KeepsWhatANotHeldSessionAndASubstituteNeed()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0], "Other", "نص"));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1]));
        foreach ((string constraint, string change) in new[]
        {
            ("ck_iep_sessions_not_held", "\"NotHeldReason\" = null where \"Number\" = 2"),
            ("ck_iep_sessions_not_held", "\"NotHeldAt\" = null where \"Number\" = 2"),
            ("ck_iep_sessions_not_held", "\"NotHeldBy\" = null where \"Number\" = 2"),
            ("ck_iep_sessions_not_held", "\"NotHeldReason\" = 'IepEnded' where \"Number\" = 2"),
            ("ck_iep_sessions_not_held", "\"NotHeldText\" = 'x' where \"Number\" = 2"),
            ("ck_iep_sessions_not_held", "\"NotHeldText\" = null where \"Number\" = 1"),
            ("ck_iep_sessions_not_held", "\"NotHeldReason\" = 'StaffAbsent' where \"Number\" = 3"),
            ("ck_iep_sessions_not_held", "\"Status\" = 'NotHeld' where \"Number\" = 3"),
            ("ck_iep_sessions_planned", "\"SessionNote\" = 'x' where \"Number\" = 2"),
            ("ck_iep_sessions_substitute", "\"SubstituteId\" = \"ProviderId\" where \"Number\" = 3"),
        })
        {
            PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync($"update iep.iep_sessions set {change}"));
            Assert.Equal((constraint, change), (refused.ConstraintName, change));
        }
    }
}
