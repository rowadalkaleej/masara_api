using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 87: when the guardians are told that something changed in what they see of an IEP.</summary>
public sealed class GuardianIepNewsTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string NewsKey = "iep.news_to_read";
    private const string ToReadKey = "iep.to_read";

    [Fact]
    public async Task AChangeOfAVisiblePart_IsTold_WithALinkToThePage_AndOneOfAHiddenPartIsNot()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActiveAsync(w, guardian, "Placement", "FamilyRole");
        await Factory.ExecuteAsync("delete from notifications.deliveries");
        Factory.Console.Clear();

        await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "ResourceRoom" }));
        JsonElement told = Assert.Single(await NewsAsync(guardian));
        Assert.Equal($"/my-children/{w.Student}/iep", Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        Assert.DoesNotContain("ResourceRoom", told.GetRawText(), StringComparison.Ordinal);
        string line = Assert.Single(Factory.Console.Lines, l => l.Contains("[notifications:console]", StringComparison.Ordinal));
        Assert.EndsWith($"| مسارة | http://localhost:4200/my-children/{w.Student}/iep", line.TrimEnd(), StringComparison.Ordinal);
        await ReadAllAsync(guardian);

        // Goals, services, the transition plan and the medical texts are hidden. The consultation always is.
        JsonElement service = SessionServices(iep)[0];
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(Id(service.GetProperty("service")), null, "Individual", 4, 30)));
        await ReadAsync(TryStopAsync(w.Huda, iep, ObjectiveNamed(iep, "SAYS")));
        await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "Work", expectedDate = InDays(50) }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/staff-note", new { text = "حساسية" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "consultations", new { heldOn = InDays(0), participants = "محمد", topic = "النطق" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم" }));
        Assert.Single(await NewsAsync(guardian));

        await ReadAsync(TryPutAsync(w.Huda, iep, "family-role", new { guidance = "القراءة" }));
        Assert.Equal(2, (await NewsAsync(guardian)).Length);
        foreach (HttpClient other in new[] { w.Huda, w.Layla, w.Mohamed, w.Ahmed })
        {
            Assert.Empty(await ToldAsync(other, NewsKey));
        }
    }

    [Fact]
    public async Task WithinAVisiblePart_WhatOnlyTheStaffReads_IsNoNews()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActiveAsync(w, guardian, "GoalsAndObjectives", "Services", "BehaviourPlan", "TransitionPlan");
        JsonElement looks = ObjectiveNamed(iep, "LOOKS");

        // Priority, a Pending objective, a total by hand, and an empty section.
        await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, looks, v => v["priority"] = 9));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, Own(iep), v => v["target"] = 7));
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(SessionServices(iep)[0], "/total"), new { totalSessions = 5 }));
        await ReadAsync(TryAddSectionAsync(w.Huda, iep, "BehaviourPlan"));
        Assert.Empty(await NewsAsync(guardian));

        // The target of one that they see, and the approval of the other.
        await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, looks, v => v["target"] = 9));
        Assert.Single(await NewsAsync(guardian));
        await ReadAllAsync(guardian);
        await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep)));
        Assert.Equal(2, (await NewsAsync(guardian)).Length);
    }

    [Fact]
    public async Task WhatIsWrittenAboutTheStudent_IsNewsWhenTheGuardianReadsIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        // NAME is on the IEP. EYE and WORDS are not, and the present level names all three.
        await ApproveAsync(await SubmitAsync(w));
        await DrainOutboxAsync();
        JsonElement iep = await ReadyAsync(w, await OnlyIepAsync(w.Huda, w.Student));
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(200), ["PresentLevel", "FamilyPriorities"]));
        await DrainOutboxAsync();
        await ReadAllAsync(guardian);
        string level = $"present-levels/{Id(iep.GetProperty("presentLevel")[0])}";

        // The student's own views are hidden, and the guardian does not read of a point that is not on the IEP.
        await ReadAsync(TryPutAsync(w.Huda, iep, "student-views", new { text = "أحب الرسم" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, level, Level("جلسات نطق.\nمدخل NAME", "جلسات نطق.\nEntry NAME")));
        Assert.Empty(await NewsAsync(guardian));

        await ReadAsync(TryPutAsync(w.Huda, iep, level, Level("يتواصل بالإشارة.", "Points at things.")));
        JsonElement told = Assert.Single(await NewsAsync(guardian));
        Assert.DoesNotContain("Points at things", told.GetRawText(), StringComparison.Ordinal);
        await ReadAllAsync(guardian);
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم مبكرا" }));
        Assert.Equal(2, (await NewsAsync(guardian)).Length);
        await ReadAllAsync(guardian);

        // Newly shown, with something in it and without.
        await ReadAsync(TryShowAsync(w.Huda, iep, "FamilyPriorities", "StudentViews"));
        Assert.Equal(3, (await NewsAsync(guardian)).Length);
        await ReadAllAsync(guardian);
        await ReadAsync(TryPutAsync(w.Huda, iep, level, new { strengths = new { }, needs = new { en = "Entry EYE" } }));
        await ReadAsync(TryShowAsync(w.Huda, iep, "PresentLevel", "FamilyPriorities", "StudentViews"));
        Assert.Equal(3, (await NewsAsync(guardian)).Length);

        static object Level(string needsAr, string needsEn) =>
            new { strengths = new { ar = "يحب الموسيقى.", en = "يحب الموسيقى." }, needs = new { ar = needsAr, en = needsEn } };
    }

    [Fact]
    public async Task ManyEditsInARow_AreOneMessage_UntilItIsRead_OrTheNextDay()
    {
        MoveTo(1, 9);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();
        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement"));

        // Nobody has read yet that there is an IEP, so the changes add nothing to it.
        await ChangeAsync(w.Huda, "ResourceRoom");
        Assert.Empty(await NewsAsync(guardian));
        Assert.Single(await ToldAsync(guardian, ToReadKey));

        await ReadAllAsync(guardian);
        foreach (string kind in new[] { "SpecialClass", "FullInclusion", "ResourceRoom" })
        {
            await ChangeAsync(w.Huda, kind);
        }

        Assert.Single(await NewsAsync(guardian));
        await ReadAllAsync(guardian);
        await ChangeAsync(w.Huda, "SpecialClass");
        await ChangeAsync(w.Huda, "FullInclusion");
        Assert.Equal(2, (await NewsAsync(guardian)).Length);

        // The last one is still unread on the next day in Riyadh, and a new change is told all the same.
        MoveTo(1, 9);
        Factory.Console.Clear();
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient later = await GuardianAsync(SalemsPhone);
        await ChangeAsync(huda, "ResourceRoom");
        await ChangeAsync(huda, "SpecialClass");
        Assert.Equal(3, (await NewsAsync(later)).Length);

        async Task ChangeAsync(HttpClient supervisor, string kind)
        {
            await ReadAsync(TryPutAsync(supervisor, iep, "placement", new { kind }));
            await DrainOutboxAsync();
        }
    }

    [Fact]
    public async Task APartThatIsNewlyShown_IsTold_AndHidingOneIsNot()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActiveAsync(w, guardian, "Placement");

        // The progress has nothing to show yet, and nobody wrote a behaviour plan.
        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement", "Progress", "BehaviourPlan"));
        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement"));
        Assert.Empty(await NewsAsync(guardian));

        // Shown and hidden again before the message goes out.
        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement", "Services"));
        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement"));
        Assert.Empty(await NewsAsync(guardian));

        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement", "Services"));
        Assert.Single(await NewsAsync(guardian));
        await ReadAllAsync(guardian);
        await ReadAsync(TryShowAsync(w.Huda, iep, "Services"));
        Assert.Single(await NewsAsync(guardian));

        // Also on a Completed IEP.
        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        await ReadAsync(TryShowAsync(w.Huda, iep, "Placement", "Services"));
        Assert.Equal(2, (await NewsAsync(guardian)).Length);
    }

    [Fact]
    public async Task OnADraft_AndOnAnIepWithNothingShown_NobodyIsTold()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "ResourceRoom" }));

        // What changed on the Draft goes out only after the activation, and is no news of its own.
        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100), ["Placement"]));
        Assert.Empty(await NewsAsync(guardian));
        Assert.Single(await ToldAsync(guardian, ToReadKey));

        await ReadAllAsync(guardian);
        await ReadAsync(TryShowAsync(w.Huda, iep));
        await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "SpecialClass" }));
        Assert.Empty(await NewsAsync(guardian));
    }

    /// <summary>An Active IEP with LOOKS and SAYS that shows these parts. The guardian has read that there is one.</summary>
    private async Task<JsonElement> ActiveAsync(SectionWorld w, HttpClient guardian, params string[] parts)
    {
        await TwoObjectivesAsync(w);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(200), parts));
        await DrainOutboxAsync();
        await ReadAllAsync(guardian);
        return iep;
    }

    private async Task<JsonElement[]> NewsAsync(HttpClient guardian)
    {
        await DrainOutboxAsync();
        return await ToldAsync(guardian, NewsKey);
    }

    private static Task ReadAllAsync(HttpClient guardian) =>
        SendAsync(guardian, HttpMethod.Post, "/api/v1/notifications/me/read-all", null, HttpStatusCode.NoContent);

    private static Task<HttpResponseMessage> TryShowAsync(HttpClient client, JsonElement iep, params string[] parts) =>
        TryPutAsync(client, iep, "guardian-view", new { guardianSees = parts });
}
