using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 91: who holds a session in place of its provider. Mohamed gives the sessions, and Rami, a teacher on the care team, stands
/// in.</summary>
public sealed class SubstituteTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string NotOnCareTeam = "iep.sessions.substitute_not_on_care_team";
    private const string NotYourResult = "iep.session_results.not_yours";

    [Fact]
    public async Task ASupervisorSetsChangesAndTakesOffASubstitute_WhoIsOnTheCareTeam()
    {
        using Recording r = await RecordingAsync();
        (await StaffAsync(r.World.Ahmed, "outsider", Specialist, Riyadh)).Dispose();
        (await StaffAsync(r.World.Ahmed, "hind", Teacher, Riyadh)).Dispose();
        Guid outsider = await Factory.UserIdAsync("outsider@masara.test");
        Guid hind = await JoinCareTeamAsync(r.World.World, "hind@masara.test");
        JsonElement planned = await ReadSessionAsync(r.Huda, r.Sessions[0]);
        Assert.True(Is(planned, "canSetSubstitute"));

        JsonElement set = await ReadAsync(TrySubstituteAsync(r.Huda, planned, r.RamiId, Version(planned)));

        Assert.Equal((r.World.MohamedId, r.RamiId, "Planned"), (Id(set.GetProperty("provider")), Id(set.GetProperty("substitute")), Text(set, "status")));
        Assert.NotEqual(Version(planned), Version(set));
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal(("SubstituteChanged", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("substitute", null, "rami")], ChangesOf(line));

        // Each is refused, and changes nothing.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOnCareTeam, TrySubstituteAsync(r.Huda, planned, outsider));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOnCareTeam, TrySubstituteAsync(r.Huda, planned, Guid.CreateVersion7()));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.substitute_is_provider", TrySubstituteAsync(r.Huda, planned, r.World.MohamedId));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TrySubstituteAsync(r.Huda, planned, hind, Version(planned)));
        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TrySubstituteAsync(reader, planned, hind));
            Assert.False(Is(await ReadSessionAsync(reader, planned), "canSetSubstitute"));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TrySubstituteAsync(r.World.Omar, planned, hind));
        Assert.Equal(r.RamiId, Id((await ReadSessionAsync(r.Huda, planned)).GetProperty("substitute")));

        await ReadAsync(TrySubstituteAsync(r.World.Layla, planned, hind));
        JsonElement none = await ReadAsync(TrySubstituteAsync(r.Huda, planned, null));
        Assert.True(IsNull(none, "substitute"));
        Assert.Equal([("substitute", "hind", null)], ChangesOf((await HistoryAsync(r.Huda, r.Iep))[0]));

        // The substitute is told nothing.
        await DrainOutboxAsync();
        Assert.DoesNotContain((await GetAsync(r.Rami, "/api/v1/notifications/me?pageSize=100")).GetProperty("page").GetProperty("items").EnumerateArray(),
            n => (Text(n, "templateKey") ?? "").StartsWith("iep.session", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheSubstitute_RecordsTheObjectivesOfTheProvider_InThatSessionOnly()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));

        JsonElement draft = await ReadAsync(TryStartAsync(r.Rami, r.Sessions[0]));

        // Those of Mohamed, and not the one that Rami is responsible for.
        Assert.Equal($"{Answers}:-, {Looks}:-, {Says}:-", BoardOf(draft));
        Assert.Equal((true, true), (Is(draft, "isMine"), Is(draft, "canRecord")));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYourResult, TryRecordAsync(r.Rami, draft, Record(Score(Own(r.Iep, Shares), 3))));
        JsonElement signed = await ReadAsync(TrySignSessionAsync(r.Rami, draft, Record(Score(Own(r.Iep, Looks), 7))));
        Assert.Equal(("Complete", r.RamiId, r.World.MohamedId),
            (Text(signed, "status"), Id(signed.GetProperty("signedBy")), Id(Card(signed, Looks).GetProperty("responsible"))));

        // No other session of Mohamed's, and nobody else is responsible for the objectives now.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryStartAsync(r.Rami, r.Sessions[1]));
        Assert.Equal(r.World.MohamedId, Id(Own(await OnlyIepAsync(r.Huda, r.World.Student), Looks).GetProperty("responsible")));

        // They propose a change of it too, of the same objectives.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYourResult, TryChangeSessionAsync(r.Rami, signed, Record(Score(Own(r.Iep, Shares), 3))));
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(r.Rami, signed, Record(Score(Own(r.Iep, Looks), 6))));
        Assert.Equal("6", ResultOf(await ReadAsync(TryAcceptAsync(r.Huda, signed, ChangesIn(proposed)[0])), Looks));
    }

    [Fact]
    public async Task WhileOneIsSet_TheProviderDoesNothingWithTheSession_AndDoesNotReadItsDraft()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[1], r.RamiId));

        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryNotHeldAsync(r.Mohamed, r.Sessions[0]));
        JsonElement read = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        Assert.Equal((false, false, false), (Is(read, "isMine"), Is(read, "canStart"), Is(read, "canMarkNotHeld")));

        await ReadAsync(TryStartAsync(r.Rami, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Rami, r.Sessions[0], RecordOf(Today, 45, "SECRET-NOTE", null, Score(Own(r.Iep, Looks), 7))));
        read = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        Assert.Equal(("Draft", true, string.Empty), (Text(read, "status"), Is(read, "isContentHidden"), BoardOf(read)));
        Assert.DoesNotContain("SECRET", read.GetRawText(), StringComparison.Ordinal);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryRecordAsync(r.Mohamed, r.Sessions[0], Record()));
        await ReadAsync(TrySignSessionAsync(r.Rami, r.Sessions[0], Record()));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryChangeSessionAsync(r.Mohamed, r.Sessions[0], RecordOf(Today, 30, null, null)));

        // The other one is held by nobody. Once the substitute is taken off, it is his again.
        await ReadAsync(TryNotHeldAsync(r.Rami, r.Sessions[1]));
        await ReadAsync(TrySetBackAsync(r.Rami, r.Sessions[1]));
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[1], null));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryUndoAsync(r.Rami, r.Sessions[1]));
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("Incomplete")]
    [InlineData("Complete")]
    [InlineData("NotHeld")]
    public async Task OnlyAPlannedSession_GetsOne(string status)
    {
        using Recording r = await RecordingAsync();
        await SetSessionStatusAsync(r.Service, 1, status);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_planned", TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));
        Assert.False(Is(await ReadSessionAsync(r.Huda, r.Sessions[0]), "canSetSubstitute"));
    }

    [Fact]
    public async Task ASubstituteWhoBecomesTheProvider_IsNoSubstituteAnyMore_AndAnotherOneStays()
    {
        using Recording r = await RecordingAsync();
        (await StaffAsync(r.World.Ahmed, "hind", Teacher, Riyadh)).Dispose();
        Guid hind = await JoinCareTeamAsync(r.World.World, "hind@masara.test");
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[1], hind));

        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId }));

        JsonElement[] sessions = await SessionsOfAsync(r.Huda, r.Iep, r.Service);
        Assert.All(sessions, s => Assert.Equal(r.RamiId, Id(s.GetProperty("provider"))));
        Assert.Equal([null, hind, null, null], sessions.Select(s => IsNull(s, "substitute") ? (Guid?)null : Id(s.GetProperty("substitute"))));
        await ReadAsync(TryStartAsync(r.Rami, r.Sessions[0]));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryStartAsync(r.Rami, r.Sessions[1]));
    }

    /// <summary>Those of a day that has passed stay with Mohamed when somebody else gives the service. With another day such a session goes to them.</summary>
    [Fact]
    public async Task WithAnotherDayToo_ASubstituteDoesNotStandInForThemselves()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Today));
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryPutAsync(huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId }));
        JsonElement read = await ReadSessionAsync(huda, r.Sessions[0]);
        Assert.Equal((r.World.MohamedId, r.RamiId), (Id(read.GetProperty("provider")), Id(read.GetProperty("substitute"))));

        read = await ReadAsync(TryPlanAsync(huda, r.Sessions[0], Thursday));

        Assert.Equal((r.RamiId, true), (Id(read.GetProperty("provider")), IsNull(read, "substitute")));
    }

    [Fact]
    public async Task ASubstituteWhoLeftTheCareTeam_HasNoAccess_AndASupervisorSetsAnother()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));
        await RemoveMemberAsync(r.Huda, r.World.Student, r.RamiId);

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryStartAsync(r.Rami, r.Sessions[0]));
        Assert.Empty(await ItemsAsync(r.Rami, "/api/v1/iep/sessions/mine"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotOnCareTeam, TrySubstituteAsync(r.Huda, r.Sessions[1], r.RamiId));

        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], null));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
    }
}
