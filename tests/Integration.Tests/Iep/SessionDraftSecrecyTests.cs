using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Integration.Tests.Diagnosis;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 89: who reads what a Draft session says. The others see that it is one, and nothing of what is in it.</summary>
public sealed partial class SessionDraftSecrecyTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string Secret = "SECRET-NOTE";

    /// <summary>What would tell that something is recorded, with the value that it has when nothing is.</summary>
    private static readonly string[] Content =
        ["runningSince", "heldDate", "actualMinutes", "sessionNote", "internalNote", "recordedBy", "signedBy", "signedAt", "completedBy", "completedAt", "missing"];

    [Fact]
    public async Task WhoDoesNotRecordIt_SeesThatItIsADraft_AndNothingThatIsInIt()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(r.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        await RecordSecretsAsync(r, 0, keepRunning: false);
        await RecordSecretsAsync(r, 1);

        foreach (HttpClient reader in new[] { r.Rami, sara, coordinator, r.World.Ahmed })
        {
            foreach (JsonElement session in r.Sessions[..2])
            {
                JsonElement read = await ReadSessionAsync(reader, session);
                Assert.Equal(("Draft", true), (Text(read, "status"), Is(read, "isContentHidden")));
                Assert.All(Content, c => Assert.True(IsNull(read, c), c));
                Assert.Equal(string.Empty, BoardOf(read));
                Assert.Equal((false, false, false, false, false), (Is(read, "canStart"), Is(read, "canUndoStart"), Is(read, "canRecord"),
                    Is(read, "canSign"), Is(read, "canComplete")));
            }

            JsonElement[] listed = await SessionsOfAsync(reader, r.Iep, r.Service);
            Assert.Equal(["Draft", "Draft", "Planned", "Planned"], listed.Select(s => Text(s, "status")));
            Assert.All(listed, s => Assert.True(IsNull(s, "heldDate") && !Is(s, "canStart") && !Is(s, "canRecord")));
            string all = string.Concat((await HistoryAsync(reader, r.Iep)).Concat(listed).Select(e => e.GetRawText()));
            Assert.DoesNotContain(Secret, all, StringComparison.Ordinal);
            Assert.Empty(await ItemsAsync(reader, NeedingAction));
        }

        // Who records it reads it, the Supervisors included.
        foreach (HttpClient recorder in new[] { r.Mohamed, r.Huda, r.World.Layla })
        {
            JsonElement read = await ReadSessionAsync(recorder, r.Sessions[0]);
            Assert.Equal((false, Secret, Secret, Today),
                (Is(read, "isContentHidden"), Text(read, "sessionNote"), Text(read, "internalNote"), Text(read, "heldDate")));
            JsonElement listed = (await SessionsOfAsync(recorder, r.Iep, r.Service))[0];
            Assert.Equal((Today, true), (Text(listed, "heldDate"), Is(listed, "canRecord")));
        }
    }

    [Fact]
    public async Task AnIncompleteAndACompleteSession_AreReadByEveryReaderOfTheIep_WithTheInternalNote()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        await RecordSecretsAsync(r, 0, keepRunning: false);
        await RecordSecretsAsync(r, 1);
        object record = RecordOf(Today, null, Secret, Secret, Score(Own(r.Iep, Looks), 8, Secret));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], record, finishLater: true));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[1], RecordOf(Today, 45, Secret, Secret, Score(Own(r.Iep, Looks), 8, Secret))));

        foreach (HttpClient reader in new[] { r.Rami, sara })
        {
            JsonElement incomplete = await ReadSessionAsync(reader, r.Sessions[0]);
            Assert.Equal(("Incomplete", false, Secret, Today),
                (Text(incomplete, "status"), Is(incomplete, "isContentHidden"), Text(incomplete, "internalNote"), Text(incomplete, "heldDate")));
            Assert.Equal(["ActualMinutes"], MissingIn(incomplete));

            // Those with a result, to read.
            Assert.Equal($"{Looks}:8!", BoardOf(incomplete));
            Assert.Equal($"{Looks}:8!", BoardOf(await ReadSessionAsync(reader, r.Sessions[1])));
            Assert.Equal([Today, Today, null, null], (await SessionsOfAsync(reader, r.Iep, r.Service)).Select(s => Text(s, "heldDate")));
        }
    }

    [Fact]
    public async Task ADraft_IsHiddenFromTheProviderWhoLeft_AndAfterTheEndOfTheIepFromTheSameReaders()
    {
        using Recording r = await RecordingAsync();
        await RecordSecretsAsync(r, 0);
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        Assert.True(Is(await ReadSessionAsync(r.Rami, r.Sessions[0]), "isContentHidden"));
        Assert.Equal((Secret, $"{Looks}:8!"), (Text(await ReadSessionAsync(r.Mohamed, r.Sessions[0]), "sessionNote"),
            BoardOf(await ReadSessionAsync(r.Huda, r.Sessions[0]))));

        await RemoveMemberAsync(r.Huda, r.World.Student, r.World.MohamedId);
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, r.Mohamed.GetAsync(TestApi.Url(SessionUrl(r.Sessions[0]))));
    }

    /// <summary>Rami is responsible for the objective, and does not read the Draft that has a result for it.</summary>
    [Fact]
    public async Task NoRefusal_SaysWhatADraftHas()
    {
        using Recording r = await RecordingAsync();
        await RecordSecretsAsync(r, 0);
        await ReadAsync(TryRecordAsync(r.Huda, r.Sessions[0], RecordOf(Today, 45, Secret, Secret, Score(Own(r.Iep, Shares), 2, Secret))));

        // The same for each of these, whatever is in it, and whatever they send.
        List<string> refusals = [];
        foreach (JsonElement session in r.Sessions[..2])
        {
            foreach (Task<HttpResponseMessage> request in new[]
            {
                TryUndoAsync(r.Rami, session), TryRecordAsync(r.Rami, session, Record(Score(Own(r.Iep, Shares), 2)), version: 1),
                TrySignSessionAsync(r.Rami, session, Record()), TryCompleteSessionAsync(r.Rami, session, Record()),
            })
            {
                JsonElement refused = await ReadAsync(request, HttpStatusCode.Forbidden);
                refusals.Add($"{Text(refused, "code")} {Text(refused, "detail")}");
            }
        }

        Assert.StartsWith(SessionNotYours, Assert.Single(refusals.Distinct()), StringComparison.Ordinal);

        // This one cannot be let through. It names no session, no result and no Draft.
        JsonElement inUse = await ReadAsync(
            TryEditObjectiveAsync(r.Rami, r.Iep, Own(r.Iep, Shares), v => (v["measurementType"], v["target"]) = ("PercentCorrect", 80)), HttpStatusCode.Conflict);
        Assert.Equal("iep.objectives.measure_in_use", Text(inUse, "code"));
        Assert.All(["result", "Draft", Secret, Id(r.Sessions[0]).ToString()], w => Assert.DoesNotContain(w, inUse.GetRawText(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task NeitherTheAuditLog_NorTheEventsOfTheModule_HaveAnythingOfIt()
    {
        using Recording r = await RecordingAsync();

        await RecordSecretsAsync(r, 0);
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], RecordOf(Today, 45, Secret, Secret, Score(Own(r.Iep, Looks), 8, Secret))));

        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.audit_logs where new_values::text like '%SECRET-NOTE%'"));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where content::text like '%SECRET-NOTE%'"));
    }

    /// <summary>Every route of one session, as the host has them.</summary>
    [Fact]
    public async Task NoRouteOfASession_IsThere_ForATeacherOfTheGroupOrAGuardian()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        JsonElement[] sessions = await ItemsAsync(w.Mohamed, $"{IepUrl(Id(iep))}/{UrlOf(Assert.Single(SessionServices(iep)), "/sessions/undated")}");
        await StartAndLeaveAsync(w.Mohamed, sessions[0], InDays(0));
        await ReadAsync(TryStartAsync(w.Mohamed, sessions[1]));
        await ReadAsync(TrySignSessionAsync(w.Mohamed, sessions[1], RecordOf(InDays(0), 45, null, null, Score(Own(iep, "Counts to ten"), 5))));
        RouteEndpoint[] routes =
        [
            .. Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1/iep/sessions/{sessionId:guid}", StringComparison.Ordinal)),
        ];
        Assert.Equal(23, routes.Length);

        foreach (RouteEndpoint route in routes)
        {
            string action = AnyId().Replace(
                route.RoutePattern.RawText!["/api/v1/iep/sessions/{sessionId:guid}".Length..].TrimEnd('/'), Guid.CreateVersion7().ToString());
            HttpMethod method = new(Assert.Single(route.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods));
            foreach (JsonElement session in sessions[..3])
            {
                foreach (HttpClient stranger in new[] { c.Noura, guardian })
                {
                    await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, action == "/files"
                        ? SessionFileTestBase.TryAddFileAsync(stranger, session, "Photo")
                        : SendVersionedAsync(
                            stranger, method, SessionUrl(session, action),
                            method == HttpMethod.Get ? null
                                : new { plannedDate = InDays(1), record = Record(), reason = "StudentAbsent", isHidden = true, isShown = true, fileKind = "Photo" }, null));
                }
            }
        }

        Assert.Empty(await ItemsAsync(c.Noura, NeedingAction));
        Assert.Empty(await ItemsAsync(guardian, NeedingAction));
    }

    /// <summary>That a file is shown or required says that there is one, or what the session is about. Rami reads the IEP, and not the Draft.</summary>
    [Fact]
    public async Task TheHistory_SaysNothingOfTheFilesOfADraft_UntilItIsSigned()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        JsonElement[] before = await HistoryAsync(r.Rami, r.Iep);
        session = await SessionFileTestBase.AddFileAsync(r.Mohamed, session, "Video");
        string file = SessionUrl(session, $"/files/{Id(session.GetProperty("files")[0])}");

        await ReadAsync(SendVersionedAsync(r.Huda, HttpMethod.Put, $"{file}/guardian-view", new { isShown = true }, null));
        await ReadAsync(SendVersionedAsync(r.Huda, HttpMethod.Post, SessionUrl(session, "/required-files"), new { fileKind = "Video" }, null));

        string[] lines = ["SessionFileRequired", "SessionFileGuardianViewChanged"];
        Assert.Equal(lines, KindsOf(await HistoryAsync(r.Huda, r.Iep), 2));
        Assert.Equal(lines, KindsOf(await HistoryAsync(r.Mohamed, r.Iep), 2));
        Assert.Equal(before.Select(l => l.GetRawText()), (await HistoryAsync(r.Rami, r.Iep)).Select(l => l.GetRawText()));
        Assert.Equal(before.Length, Number(await GetAsync(r.Rami, $"{IepUrl(Id(r.Iep))}/history?pageSize=1"), "totalCount"));

        // From the signature on everybody reads what is in the session, and the lines with it.
        await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Record(), finishLater: true));
        string[] known = KindsOf(await HistoryAsync(r.Rami, r.Iep), 3);
        Assert.Equal(["SessionSigned", .. lines], known);
    }

    [GeneratedRegex(@"\{\w+:guid\}")]
    private static partial Regex AnyId();

    /// <summary>Mohamed starts it and saves a record that is full of secrets.</summary>
    private static async Task RecordSecretsAsync(Recording r, int index, bool keepRunning = true)
    {
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[index]));
        await ReadAsync(TryRecordAsync(
            r.Mohamed, r.Sessions[index], RecordOf(Today, 33, Secret, Secret, Score(Own(r.Iep, Looks), 8, Secret)), keepRunning));
    }
}
