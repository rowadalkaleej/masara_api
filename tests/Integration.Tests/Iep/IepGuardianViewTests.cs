using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 82: what a Supervisor confirms that the guardian sees of an IEP, and how the guardian is told. What they
/// read is in <see cref="GuardianIepTests"/>.</summary>
public sealed class IepGuardianViewTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string ToReadKey = "iep.to_read";
    private const string NeverShown = "iep.guardian_view.never_shown";

    private static readonly string[] Standard =
    [
        "GoalsAndObjectives", "Services", "Accommodations", "Progress", "Placement", "SupportServices", "TransitionPlan", "FamilyRole", "PresentLevel",
        "FamilyPriorities",
    ];

    private static readonly string[] BehaviourServices = ["BehaviourPlan", "Services", "Services"];

    [Fact]
    public async Task BeforeTheActivation_NothingIsConfirmedOrTold_AndTheSettingsSayWhatIsSelected()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        Assert.True(IsNull(iep, "guardianView"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.guardian_view.active_only", TryShowAsync(w.Huda, iep, Standard));
        Assert.Equal(Standard, Strings(await ActivationAsync(w.Huda, iep), "guardianSees"));
        await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => s["guardianSees"] = JsonSerializer.SerializeToNode(GoalsAndServices))));
        Assert.Equal(GoalsAndServices, Strings(await ActivationAsync(w.Huda, iep), "guardianSees"));

        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(guardian, ToReadKey));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, guardian.GetAsync(TestApi.Url(IepUrl(Id(iep)))));
    }

    [Fact]
    public async Task TheActivationCarriesTheConfirmedChoices_AndTheGuardianIsToldOnce_WithALinkOnlyOutsideTheApp()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();

        // The guardian was told of the diagnosis today, so the one link of the day went out already.
        await Factory.ExecuteAsync("delete from notifications.deliveries");
        Factory.Console.Clear();
        await AssertInvalidAsync(SendVersionedAsync(w.Huda, HttpMethod.Post, $"{IepUrl(Id(iep))}/activate", new { endDate = InDays(100) }, null), "guardianSees");

        JsonElement active = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100), BehaviourServices));

        // In the order of the catalog, each once, and not what the settings selected.
        AssertView(active, "huda", canChange: true, "Services", "BehaviourPlan");
        AssertView(await OnlyIepAsync(w.Mohamed, w.Student), "huda", canChange: false, "Services", "BehaviourPlan");
        AssertNow(active.GetProperty("guardianView"), "confirmedAt");
        Assert.Equal(Standard, Strings(active.GetProperty("settings"), "guardianSees"));

        await DrainOutboxAsync();
        JsonElement told = Assert.Single(await ToldAsync(guardian, ToReadKey));
        Assert.Equal($"/my-children/{w.Student}/iep", Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        string line = Assert.Single(Factory.Console.Lines, l => l.Contains("[notifications:console]", StringComparison.Ordinal));
        Assert.EndsWith($"| مسارة | http://localhost:4200/my-children/{w.Student}/iep", line.TrimEnd(), StringComparison.Ordinal);
        foreach (HttpClient other in new[] { w.Huda, w.Layla, w.Omar, w.Ahmed, w.Mohamed })
        {
            Assert.Empty(await ToldAsync(other, ToReadKey));
        }
    }

    [Theory]
    [InlineData("Consultation")]
    [InlineData("Reviews")]
    [InlineData("InternalNotes")]
    [InlineData("GroupSessionMedia")]
    public async Task WhatIsNeverShown_IsRefusedByName(string part)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        await AssertNamedAsync(TryActivateAsync(w.Huda, iep, InDays(100), [part, "Services"]));
        await AssertInvalidAsync(TryActivateAsync(w.Huda, iep, InDays(100), ["Everything"]), "guardianSees");
        Assert.Equal("Draft", Text(await OnlyIepAsync(w.Huda, w.Student), "status"));

        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100)));
        await AssertNamedAsync(TryShowAsync(w.Huda, iep, part, "Services"));
        await AssertInvalidAsync(TryShowAsync(w.Huda, iep, "Everything"), "guardianSees");

        // It was a part once. The files are shown one by one.
        await AssertInvalidAsync(TryShowAsync(w.Huda, iep, "PhotosVideosAndFiles"), "guardianSees");
        AssertView(await OnlyIepAsync(w.Huda, w.Student), "huda", canChange: true, GoalsAndServices);

        async Task AssertNamedAsync(Task<HttpResponseMessage> request)
        {
            JsonElement refused = await ReadAsync(request, HttpStatusCode.BadRequest);
            Assert.Equal((NeverShown, part), (Text(refused, "code"), Assert.Single(Strings(refused, "parts"))));
        }
    }

    [Fact]
    public async Task TheChoicesAreChangedLater_ByASupervisorOnly()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Put, "guardian-view", new { guardianSees = Standard }));
        int lines = (await HistoryAsync(w.Huda, iep)).Length;

        JsonElement read = await ReadAsync(TryShowAsync(w.Layla, iep, "Placement", "Services"));

        AssertView(read, "layla", canChange: true, "Services", "Placement");
        JsonElement[] history = await HistoryAsync(w.Huda, iep);
        Assert.Equal("GuardianViewChanged", Text(history[0], "kind"));
        Assert.Equal([("guardianView", "GoalsAndObjectives,Services", "Services,Placement")], ChangesOf(history[0]));

        // The same again is no edit, and keeps who confirmed it.
        AssertView(await ReadAsync(TryShowAsync(w.Huda, iep, "Services", "Placement")), "layla", canChange: true, "Services", "Placement");
        Assert.Equal(lines + 1, (await HistoryAsync(w.Huda, iep)).Length);
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, SendVersionedAsync(
            w.Huda, HttpMethod.Put, $"{IepUrl(Id(iep))}/guardian-view", new { guardianSees = Standard }, Version(iep)));

        // The setting is only what is selected before an activation.
        read = await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => s["guardianSees"] = JsonSerializer.SerializeToNode(GoalsAndServices))));
        AssertView(read, "layla", canChange: true, "Services", "Placement");

        await SetStatusAsync(Id(iep), "Completed");
        AssertView(await ReadAsync(TryShowAsync(w.Huda, iep, "Placement")), "huda", canChange: true, "Placement");
        AssertView(await OnlyIepAsync(w.Mohamed, w.Student), "huda", canChange: false, "Placement");
    }

    [Fact]
    public async Task WithNothingToSee_TheGuardianIsNotTold_UntilTheFirstPartIsShown()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        AssertView(await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100), [])), "huda", canChange: true);
        await AssertToldAsync(0);

        // Hidden again before the message goes out.
        await ReadAsync(TryShowAsync(w.Huda, iep, "Services"));
        await ReadAsync(TryShowAsync(w.Huda, iep));
        await AssertToldAsync(0);

        await ReadAsync(TryShowAsync(w.Huda, iep, "Services"));
        await AssertToldAsync(1);

        // Hiding a part tells nobody.
        await ReadAsync(TryShowAsync(w.Huda, iep));
        await AssertToldAsync(1);

        async Task AssertToldAsync(int times)
        {
            await DrainOutboxAsync();
            Assert.Equal(times, (await ToldAsync(guardian, ToReadKey)).Length);
        }
    }

    private static Task<HttpResponseMessage> TryShowAsync(HttpClient client, JsonElement iep, params string[] parts) =>
        TryPutAsync(client, iep, "guardian-view", new { guardianSees = parts });

    private static void AssertView(JsonElement iep, string by, bool canChange, params string[] parts)
    {
        JsonElement view = iep.GetProperty("guardianView");
        Assert.Equal(parts, Strings(view, "parts"));
        Assert.Equal((by, canChange), (NameOf(view.GetProperty("confirmedBy")), Is(view, "canChange")));
    }
}
