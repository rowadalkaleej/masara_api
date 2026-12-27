using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>A Supervisor takes a session service or a support service off a Draft IEP that was added by mistake. On an IEP that was ever Active it
/// is ended instead.</summary>
public sealed class RemoveServiceTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string DraftOnly = "iep.services.remove_draft_only";
    private const string ServiceNotFound = "iep.services.not_found";
    private const string WaitingKey = "iep.suggestion_waiting";

    [Fact]
    public async Task ASessionService_IsTakenOffADraft_WithItsTotal_AndTheHistorySaysWhatItWas()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        iep = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Individual", 3, 40, endDate: InDays(300)));
        string url = UrlOf(Assert.Single(SessionServices(iep)));
        iep = await ReadAsync(TryPutAsync(w.Huda, iep, $"{url}/total", new { totalSessions = 12 }));
        Assert.Empty(ListOf(iep, "responsibleWithoutService"));
        await DrainOutboxAsync();
        int told = (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length;
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryDeleteAsync(w.Huda, iep, url, Version(iep) + 1));

        JsonElement read = await ReadAsync(TryDeleteAsync(w.Huda, iep, url, Version(iep)));

        Assert.Empty(SessionServices(read));
        Assert.NotEqual(Version(iep), Version(read));

        // The one who gave it is responsible for objectives, and gives no service any more.
        Assert.Equal([w.MohamedId], ListOf(read, "responsibleWithoutService").Select(Id));
        Assert.Contains("SessionService", Strings(await ActivationAsync(w.Huda, iep), "missing"));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal(("SessionServiceRemoved", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal(
            [("sessionsPerWeek", "3"), ("sessionMinutes", "40"), ("mode", "Individual"), ("endDate", InDays(300)), ("totalByHand", "12")],
            ChangesOf(line).Where(c => c.Field != "provider").Select(c => (c.Field, c.Before)));
        Assert.All(ChangesOf(line), c => Assert.Null(c.After));
        Assert.All(line.GetProperty("changes").EnumerateArray(), c =>
            Assert.StartsWith("Entry SPEECH (", Text(c.GetProperty("of"), "en"), StringComparison.Ordinal));
        await DrainOutboxAsync();
        Assert.Equal(told + 1, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);

        await AssertRefusedAsync(HttpStatusCode.NotFound, ServiceNotFound, TryDeleteAsync(w.Huda, iep, url));

        // The right one can be added, and the Head Supervisor takes one off too.
        read = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        Assert.Empty(SessionServices(await ReadAsync(TryDeleteAsync(w.Layla, iep, UrlOf(Assert.Single(SessionServices(read)))))));
    }

    [Fact]
    public async Task OfTwoOfTheSameEntry_OnlyTheOneThatIsNamed_IsTakenOff()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        iep = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Group"));

        iep = await ReadAsync(TryDeleteAsync(w.Huda, iep, UrlOf(SessionServices(iep).Single(s => Text(s, "mode") == "Individual"))));

        Assert.Equal("Group", Text(Assert.Single(SessionServices(iep)), "mode"));
    }

    [Fact]
    public async Task ASupportService_IsTakenOffADraft_AlsoAnApprovedSuggestion_ButNotOneThatOnlyWaits()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid social = await ServiceAsync(w, "SOCIAL");
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId, outsideCentre: "مركز")));

        iep = await ReadAsync(TryDeleteAsync(w.Huda, iep, SupportUrl(Assert.Single(SupportServices(iep)))));

        Assert.Empty(SupportServices(iep));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal(("SupportServiceRemoved", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("goal", "يشارك في اللعب"), ("activities", "لقاء أسبوعي"), ("outsideCentre", "مركز")],
            ChangesOf(line).Where(c => c.Field != "responsible").Select(c => (c.Field, c.Before)));
        Assert.All(line.GetProperty("changes").EnumerateArray(), c => Assert.Equal("Entry SOCIAL", Text(c.GetProperty("of"), "en")));

        // A suggestion is approved or rejected.
        iep = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        JsonElement suggested = Assert.Single(Suggested(iep));
        await AssertRefusedAsync(HttpStatusCode.NotFound, ServiceNotFound, TryDeleteAsync(w.Huda, iep, SupportUrl(suggested)));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, WaitingKey, waiting: 1, handled: 0);

        // Once it is approved it is a service like the others.
        await ReadAsync(TryPostAsync(w.Huda, iep, $"suggestions/{Id(suggested.GetProperty("suggestion"))}/approve", null));
        iep = await ReadAsync(TryDeleteAsync(w.Huda, iep, SupportUrl(suggested)));
        Assert.Empty(SupportServices(iep));
        Assert.Empty(Suggested(iep));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, WaitingKey, waiting: 0, handled: 1);
        Assert.Contains("NoSupportService", (await ActivationAsync(w.Huda, iep)).GetProperty("warnings").EnumerateArray().Select(x => Text(x, "kind")));
    }

    [Fact]
    public async Task OnAnIepThatWasEverActive_AServiceIsEnded_AndNotTakenOff()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid social = await ServiceAsync(w, "SOCIAL");
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId)));
        iep = await ActivateAsync(w, iep);
        string[] urls = [UrlOf(Assert.Single(SessionServices(iep))), SupportUrl(Assert.Single(SupportServices(iep)))];

        await AssertKeptAsync();

        // Also once it was completed and reopened: it is no Draft again.
        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        await ReadAsync(TryReopenAsync(w.Huda, iep, InDays(100)));
        await AssertKeptAsync();
        foreach (string url in urls)
        {
            iep = await ReadAsync(TryPostAsync(w.Huda, iep, $"{url}/end", new { endDate = InDays(0) }));
        }

        Assert.True(Is(Assert.Single(SessionServices(iep)), "hasEnded") && Is(Assert.Single(SupportServices(iep)), "hasEnded"));

        async Task AssertKeptAsync()
        {
            Assert.False(CanRemove(await OnlyIepAsync(w.Huda, w.Student)));
            foreach (string url in urls)
            {
                await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryDeleteAsync(w.Huda, iep, url));
            }
        }
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranch_AndTheHeadSupervisor_TakeAServiceOff()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid speech, Guid social) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "SOCIAL"));
        JsonElement iep = await AddSessionAsync(w.Huda, await DraftAsync(w), Session(speech, w.MohamedId));
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId)));

        await AssertOnlySupervisorsAsync(w, iep,
            (HttpMethod.Delete, UrlOf(SessionServices(iep)[0]), null), (HttpMethod.Delete, SupportUrl(SupportServices(iep)[0]), null));

        Assert.Equal((true, true, false),
            (CanRemove(iep), CanRemove(await OnlyIepAsync(w.Layla, w.Student)), CanRemove(await OnlyIepAsync(w.Mohamed, w.Student))));
    }

    [Fact]
    public async Task WhatCameFromAnEarlierIep_IsTakenOffToo_WithWhatTheDraftSaysToSettle()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid social = await ServiceAsync(w, "SOCIAL");
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId)));
        iep = await ActivateAsync(w, iep);
        JsonElement next = await PrepareNextAsync(w.Huda, iep);

        // Mohamed works in Riyadh only, so in Jeddah both services need somebody else.
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        next = await GetAsync(w.Omar, IepUrl(Id(next)));
        Assert.Equal(["SessionServiceProvider", "SupportServiceResponsible"], ToSettle(next));

        next = await ReadAsync(TryDeleteAsync(w.Omar, next, UrlOf(Assert.Single(SessionServices(next)))));
        Assert.Equal(["SupportServiceResponsible"], ToSettle(next));
        next = await ReadAsync(TryDeleteAsync(w.Omar, next, SupportUrl(Assert.Single(SupportServices(next)))));
        Assert.Empty(ToSettle(next));

        // The earlier one keeps its own.
        iep = await GetAsync(w.Omar, IepUrl(Id(iep)));
        Assert.Equal((1, 1), (SessionServices(iep).Length, SupportServices(iep).Length));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TakingTheOnlyServiceOff_AndActivatingTheIep_AtOnce_TheSecondFindsWhatTheFirstDid(bool removeFirst)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        string url = UrlOf(Assert.Single(SessionServices(iep)));
        Func<Task<HttpResponseMessage>> remove = () => TryDeleteAsync(w.Layla, iep, url);
        Func<Task<HttpResponseMessage>> activate = () => TryActivateAsync(w.Huda, iep, InDays(100));

        HttpResponseMessage[] answers = await InTurnAsync(w, removeFirst ? [remove, activate] : [activate, remove]);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, removeFirst ? "iep.activation.incomplete" : DraftOnly, Task.FromResult(answers[1]));
        JsonElement read = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal(removeFirst ? ("Draft", 0) : ("Active", 1), (Text(read, "status"), SessionServices(read).Length));
    }

    private static string SupportUrl(JsonElement service) => $"support-services/{Id(service)}";

    private static bool CanRemove(JsonElement iep) => Is(iep.GetProperty("services"), "canRemove");

    private static IEnumerable<string?> ToSettle(JsonElement iep) =>
        iep.GetProperty("carriedOver").GetProperty("toSettle").EnumerateArray().Select(s => Text(s, "kind"));
}
