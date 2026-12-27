using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: whether an optional section is on an IEP.</summary>
public sealed class OptionalSectionTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private static readonly string[] All = ["behaviourPlan", "transitionPlan", "familyRole", "consultation"];

    [Fact]
    public async Task OnTheStandardTemplate_AllFourAreHidden_AndASupervisorAddsOne_AndHidesItAgainWhileItIsEmpty()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        foreach (string name in All)
        {
            JsonElement section = SectionOf(iep, name).GetProperty("section");
            Assert.Equal(("Hidden", false, false, false), (Text(section, "state"), Is(section, "isShown"), Is(section, "isAdded"), Is(section, "hasEntry")));
            Assert.Equal((true, false), (Is(section, "canAdd"), Is(section, "canRemove")));
        }

        JsonElement read = await ReadAsync(TryAddSectionAsync(w.Huda, iep, "BehaviourPlan", Version(iep)));
        JsonElement added = SectionOf(read, "behaviourPlan").GetProperty("section");
        Assert.Equal((true, true, false, false, true),
            (Is(added, "isShown"), Is(added, "isAdded"), Is(added, "hasEntry"), Is(added, "canAdd"), Is(added, "canRemove")));
        Assert.False(IsShown(read, "transitionPlan"));

        // A second time it is there already, which is no edit.
        await ReadAsync(TryAddSectionAsync(w.Layla, iep, "BehaviourPlan"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("SectionAdded", Text(line, "kind"));
        Assert.Equal([("section", null, "BehaviourPlan")], ChangesOf(line));
        Assert.Equal(2, (await HistoryAsync(w.Huda, iep)).Length);

        await SetStatusAsync(Id(iep), "Active");
        read = await ReadAsync(TryDeleteAsync(w.Huda, iep, "sections/BehaviourPlan"));
        Assert.False(IsShown(read, "behaviourPlan"));
        Assert.Equal("SectionRemoved", Text((await HistoryAsync(w.Huda, iep))[0], "kind"));
        Assert.Equal(2, await SectionEventsAsync("BehaviourPlan"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sections.not_added", TryDeleteAsync(w.Huda, iep, "sections/BehaviourPlan"));

        foreach (string wrong in new[] { "Medical", "0" })
        {
            await AssertInvalidAsync(TryAddSectionAsync(w.Huda, iep, wrong), "section");
            await AssertInvalidAsync(TryDeleteAsync(w.Huda, iep, $"sections/{wrong}"), "section");
        }
    }

    [Fact]
    public async Task TheSettingsShowASection_AndASwitchOfTheTemplateLosesNothingThatSomebodyAddedOrWrote()
    {
        using SectionWorld w = await SectionWorldAsync();

        // KIDS shows the behaviour plan and the consultation, requires the family role, and hides the transition plan.
        Guid kids = await TemplateAsync(w, "KIDS");
        JsonElement iep = await DraftAsync(w);
        Guid standard = Id(iep.GetProperty("template"));

        JsonElement read = await ReadAsync(TryPutAsync(w.Huda, iep, "template", new { templateId = kids }));
        Assert.Equal([true, false, true, true], All.Select(name => IsShown(read, name)));
        Assert.Equal("Required", Text(SectionOf(read, "familyRole").GetProperty("section"), "state"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sections.in_settings", TryDeleteAsync(w.Huda, iep, "sections/FamilyRole"));

        // Added by hand, written in, and only shown by the template.
        await ReadAsync(TryAddSectionAsync(w.Huda, iep, "TransitionPlan"));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-role", new { guidance = "القراءة قبل النوم" }));
        read = await ReadAsync(TryPutAsync(w.Huda, iep, "template", new { templateId = standard }));

        Assert.Equal([false, true, true, false], All.Select(name => IsShown(read, name)));
        JsonElement family = SectionOf(read, "familyRole");
        Assert.Equal(("Hidden", false, false, "القراءة قبل النوم"),
            (Text(family.GetProperty("section"), "state"), Is(family.GetProperty("section"), "isAdded"), Is(family.GetProperty("section"), "canRemove"),
                Text(family, "guidance")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sections.not_empty", TryDeleteAsync(w.Huda, iep, "sections/FamilyRole"));

        // Once it is empty again, nothing keeps it.
        read = await ReadAsync(TryPutAsync(w.Huda, iep, "family-role", new { }));
        Assert.False(IsShown(read, "familyRole"));

        // A template that requires what was added by hand still requires it.
        read = await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(read, s => s["transitionPlan"] = "Required")));
        Assert.Equal(("Required", true, false), (Text(SectionOf(read, "transitionPlan").GetProperty("section"), "state"),
            IsShown(read, "transitionPlan"), HasEntry(read, "transitionPlan")));
    }

    [Fact]
    public async Task OnlyASupervisorChangesTheSections_WhileTheIepIsOpen()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        Guid strategy = await StrategyAsync(w, "MODEL");
        JsonElement iep = await DraftAsync(w);
        var any = Guid.CreateVersion7();
        object behaviour = new
        {
            behaviour = "يصرخ", likelyReason = "Attention", strategyIds = new[] { strategy }, responsibleId = w.MohamedId, replacementBehaviour = "يرفع يده", whatToDo = "نتجاهل",
        };
        object action = new { description = "زيارة", responsibleId = w.MohamedId, dueDate = "2030-01-01" };
        object entry = new { heldOn = InDays(0), participants = "محمد", topic = "النطق" };
        (HttpMethod Method, string Part, object? Body)[] requests =
        [
            (HttpMethod.Post, "sections", new { section = "FamilyRole" }), (HttpMethod.Delete, "sections/FamilyRole", null),
            (HttpMethod.Post, "behaviour-plan", behaviour), (HttpMethod.Put, $"behaviour-plan/{any}", behaviour), (HttpMethod.Delete, $"behaviour-plan/{any}", null),
            (HttpMethod.Put, "transition-plan", new { type = "Work", expectedDate = "2030-01-01" }), (HttpMethod.Delete, "transition-plan", null),
            (HttpMethod.Post, "transition-plan/actions", action), (HttpMethod.Put, $"transition-plan/actions/{any}", action),
            (HttpMethod.Put, $"transition-plan/actions/{any}/done", new { isDone = true }), (HttpMethod.Delete, $"transition-plan/actions/{any}", null),
            (HttpMethod.Put, "family-role", new { guidance = "أ" }), (HttpMethod.Post, "family-role/practices", Practice(any, "Read")),
            (HttpMethod.Put, $"family-role/practices/{any}", Practice(any, "Read")), (HttpMethod.Delete, $"family-role/practices/{any}", null),
            (HttpMethod.Put, $"consultations/{any}", entry), (HttpMethod.Delete, $"consultations/{any}", null),
        ];

        await AssertOnlySupervisorsAsync(w, iep, requests);
        Assert.All(All, name => Assert.False(IsShown(iep, name)));
        JsonElement member = await OnlyIepAsync(w.Mohamed, w.Student);
        Assert.All(All, name => Assert.False(Is(SectionOf(member, name).GetProperty("section"), "canAdd")));

        await SetStatusAsync(Id(iep), "Completed");
        foreach ((HttpMethod method, string part, object? body) in requests)
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, SendVersionedAsync(w.Huda, method, $"{IepUrl(Id(iep))}/{part}", body, null));
        }
    }
}
