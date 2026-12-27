using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 80: the support services of an IEP, and those that a care team member suggests.</summary>
public sealed class SupportServiceTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string WaitingKey = "iep.suggestion_waiting";
    private const string CareTeamOnly = "iep.suggestions.care_team_only";
    private const string Decided = "iep.suggestions.decided";

    [Fact]
    public async Task ASupportService_NamesSomeoneFromTheStaffOfTheBranch_AndGivesThemNoAccess()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", Teacher, Riyadh);
        (Guid noraId, Guid omarId) = (await Factory.UserIdAsync("nora@masara.test"), await Factory.UserIdAsync("omar@masara.test"));
        Guid social = await ServiceAsync(w, "SOCIAL", sessionMinutes: null);
        JsonElement iep = await DraftAsync(w);

        // Omar works in Jeddah.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.responsible_not_staff",
            TryPostAsync(w.Huda, iep, "support-services", Support(social, omarId)));
        JsonElement changed = await ReadAsync(TryPostAsync(w.Huda, iep, "support-services",
            Support(social, noraId, startDate: "2030-01-01", endDate: "2030-06-30", outsideCentre: " مركز الأمل ")));

        JsonElement service = Assert.Single(SupportServices(changed));
        Assert.Equal(("يشارك في اللعب", "لقاء أسبوعي", "مركز الأمل"), (Text(service, "goal"), Text(service, "activities"), Text(service, "outsideCentre")));
        Assert.Equal(("2030-01-01", "2030-06-30", "nora"), (Text(service, "startDate"), Text(service, "endDate"), NameOf(service.GetProperty("responsible"))));
        Assert.True(IsNull(service, "suggestion"));
        Assert.Empty(SessionServices(changed));

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, nora.GetAsync(TestApi.Url(IepUrl(Id(iep)))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, nora.GetAsync(TestApi.Url(IepsOf(w.Student))));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(nora, ServiceEditedKey));

        // Whoever has a role in the branch can be named, a Branch Manager too.
        string?[] staff = [.. (await ItemsAsync(w.Huda, $"{IepUrl(Id(iep))}/services/staff?pageSize=100")).Select(NameOf)];
        Assert.Contains("nora", staff);
        Assert.Contains("huda", staff);
        Assert.DoesNotContain("omar", staff);
        Assert.Equal(["nora"], (await ItemsAsync(w.Huda, $"{IepUrl(Id(iep))}/services/staff?search=nor")).Select(NameOf));
        await ReadAsync(TryPutAsync(w.Huda, iep, $"support-services/{Id(service)}", Support(social, await Factory.UserIdAsync(ApiFactory.Sara))));
    }

    [Fact]
    public async Task ASupportService_IsChangedAndEnded_AndNeverDeleted()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid social = await ServiceAsync(w, "SOCIAL");
        JsonElement iep = await DraftAsync(w);
        string url = $"support-services/{Id(Assert.Single(SupportServices(await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId))))))}";

        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "support-services", new { goal = " " }), "serviceId", "goal", "activities", "responsibleId");
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, url, Support(social, w.MohamedId, startDate: "2030-01-02", endDate: "2030-01-01")), "endDate");
        JsonElement changed = await ReadAsync(TryPutAsync(w.Huda, iep, url, Support(social, await HudaIdAsync(), goal: "يلعب مع زملائه")));
        Assert.Equal(("يلعب مع زملائه", "huda"), (Text(SupportServices(changed)[0], "goal"), NameOf(SupportServices(changed)[0].GetProperty("responsible"))));
        Assert.Equal(["goal", "responsible"], ChangesOf((await HistoryAsync(w.Huda, iep))[0]).Select(c => c.Field));

        using HttpResponseMessage deleted = await w.Huda.DeleteAsync(TestApi.Url($"{IepUrl(Id(iep))}/{url}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, deleted.StatusCode);
        changed = await ReadAsync(TryPostAsync(w.Huda, iep, $"{url}/end", new { endDate = InDays(0) }));
        Assert.Equal((InDays(0), true), (Text(Assert.Single(SupportServices(changed)), "endDate"), Is(SupportServices(changed)[0], "hasEnded")));
        Assert.Equal((1L, 1L, 1L), (await RaisedAsync("IepServiceAdded"), await RaisedAsync("IepServiceChanged"), await RaisedAsync("IepServiceEnded")));

        await AssertOnlySupervisorsAsync(w, iep,
            (HttpMethod.Post, "support-services", Support(social, w.MohamedId)), (HttpMethod.Put, url, Support(social, w.MohamedId)),
            (HttpMethod.Post, $"{url}/end", new { endDate = InDays(0) }));
    }

    [Fact]
    public async Task ASuggestedSupportService_WaitsForASupervisor_AndIsPartOfTheIepOnceApproved()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient sara = await SaraAsync();
        Guid social = await ServiceAsync(w, "SOCIAL");
        JsonElement iep = await DraftAsync(w);

        await AssertRefusedAsync(HttpStatusCode.Forbidden, CareTeamOnly, TryPostAsync(sara, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPostAsync(w.Omar, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId), Version(iep)));

        Assert.Empty(SupportServices(read));
        JsonElement suggested = Assert.Single(Suggested(read));
        JsonElement suggestion = suggested.GetProperty("suggestion");
        Assert.Equal(("Waiting", w.MohamedId), (Text(suggestion, "status"), Id(suggestion.GetProperty("suggestedBy"))));
        Assert.NotEqual(Version(iep), Version(read));

        // It is no edit: the care team is not told and the history has no line. It cannot be edited as a service either.
        await DrainOutboxAsync();
        Assert.Single(await HistoryAsync(w.Huda, iep));
        Assert.Empty(await ToldAsync(w.Mohamed, ServiceEditedKey));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.services.not_found",
            TryPutAsync(w.Huda, iep, $"support-services/{Id(suggested)}", Support(social, w.MohamedId)));
        foreach (HttpClient supervisor in new[] { w.Huda, reem })
        {
            JsonElement told = Assert.Single(await ToldAsync(supervisor, WaitingKey));
            Assert.Equal(IepLink(iep), Text(told, "link"));
            Assert.True(IsNull(told, "handledAt"));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain("يشارك في اللعب", told.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Empty(await ToldAsync(w.Layla, WaitingKey));

        string url = $"suggestions/{Id(suggestion)}";
        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Post, $"{url}/approve", null), (HttpMethod.Post, $"{url}/reject", new { }));
        read = await ReadAsync(TryPostAsync(w.Huda, iep, $"{url}/approve", null));

        Assert.Empty(Suggested(read));
        suggestion = Assert.Single(SupportServices(read)).GetProperty("suggestion");
        Assert.Equal(("Approved", "huda"), (Text(suggestion, "status"), NameOf(suggestion.GetProperty("decidedBy"))));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("SupportServiceAdded", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Mohamed, ServiceEditedKey));
        Assert.Equal(1, await RaisedAsync("IepServiceAdded"));

        // Nobody is waited for any more, whoever decided.
        Assert.False(IsNull(Assert.Single(await ToldAsync(reem, WaitingKey)), "handledAt"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Decided, TryPostAsync(w.Layla, iep, $"{url}/reject", new { }));
    }

    [Fact]
    public async Task ARejectedSuggestion_NeverBecomesPartOfTheIep_AndShowsTheReason()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid social = await ServiceAsync(w, "SOCIAL");
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        string url = $"suggestions/{Id(Suggested(read)[0].GetProperty("suggestion"))}";

        await AssertInvalidAsync(TryPostAsync(w.Layla, iep, $"{url}/reject", new { reason = new string('a', 2001) }), "reason");
        await ReadAsync(TryPostAsync(w.Layla, iep, $"{url}/reject", new { reason = "يحصل عليه خارج المدرسة" }));

        read = await OnlyIepAsync(w.Mohamed, w.Student);
        Assert.Empty(SupportServices(read));
        JsonElement suggestion = Assert.Single(Suggested(read)).GetProperty("suggestion");
        Assert.Equal(("Rejected", "layla", "يحصل عليه خارج المدرسة"),
            (Text(suggestion, "status"), NameOf(suggestion.GetProperty("decidedBy")), Text(suggestion, "reason")));

        // Decided before the message went out.
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(reem, WaitingKey));
        Assert.Single(await HistoryAsync(w.Huda, iep));

        await SetStatusAsync(Id(iep), "Completed");
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep,
            TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        Assert.False(Is((await OnlyIepAsync(w.Mohamed, w.Student)).GetProperty("services"), "canSuggest"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.suggestions.not_found", RejectUnknownAsync());

        async Task<HttpResponseMessage> RejectUnknownAsync()
        {
            await SetStatusAsync(Id(iep), "Active");
            return await TryPostAsync(w.Huda, iep, $"suggestions/{Guid.CreateVersion7()}/reject", new { });
        }
    }

    [Fact]
    public async Task TwoSupervisorsWhoDecideAtOnce_DecideOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid social = await ServiceAsync(w, "SOCIAL");
        JsonElement iep = await DraftAsync(w);
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        string url = $"suggestions/{Id(Suggested(read)[0].GetProperty("suggestion"))}";

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryPostAsync(w.Huda, iep, $"{url}/approve", null), () => TryPostAsync(w.Layla, iep, $"{url}/reject", new { }));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Decided, Task.FromResult(answers[1]));
        Assert.Single(SupportServices(await OnlyIepAsync(w.Huda, w.Student)));
    }

    [Fact]
    public async Task ADecidedSuggestion_IsHandledForEveryoneWhoWasTold_AndTheOthersStillWait()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid social = await ServiceAsync(w, "SOCIAL");
        JsonElement iep = await DraftAsync(w);
        for (int i = 0; i < 3; i++)
        {
            iep = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        }

        Guid[] suggestions = [.. Suggested(iep).Select(s => Id(s.GetProperty("suggestion")))];
        await AssertReemAsync(waiting: 3, handled: 0);

        // Another edit decides nothing.
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم" }));
        await AssertReemAsync(waiting: 3, handled: 0);
        await ReadAsync(TryPostAsync(w.Huda, iep, $"suggestions/{suggestions[0]}/approve", null));
        await AssertReemAsync(waiting: 2, handled: 1);
        await ReadAsync(TryPostAsync(w.Huda, iep, $"suggestions/{suggestions[1]}/reject", new { }));
        await AssertReemAsync(waiting: 1, handled: 2);

        // The student moves, and a Supervisor of the new branch decides.
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await ReadAsync(TryPostAsync(w.Omar, iep, $"suggestions/{suggestions[2]}/reject", new { }));
        await AssertReemAsync(waiting: 0, handled: 3);

        async Task AssertReemAsync(int waiting, int handled)
        {
            await DrainOutboxAsync();
            await AssertWaitingAsync(reem, WaitingKey, waiting, handled);
        }
    }

    [Fact]
    public async Task WhoMaySuggest_IsSaidInTheAnswer()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        await DraftAsync(w);

        foreach ((HttpClient client, bool may) in new[] { (w.Huda, true), (w.Layla, true), (w.Mohamed, true), (sara, false), (w.Ahmed, false) })
        {
            Assert.Equal(may, Is((await OnlyIepAsync(client, w.Student)).GetProperty("services"), "canSuggest"));
        }
    }
}
