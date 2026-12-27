using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the one transition plan of an IEP, with its actions.</summary>
public sealed class TransitionPlanTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string NoPlan = "iep.transition_plan.not_found";

    [Fact]
    public async Task ATransitionPlan_HasATypeADateAndActions_ThatAreTickedAsDone()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", Teacher, Riyadh);
        Guid noraId = await Factory.UserIdAsync("nora@masara.test");
        JsonElement iep = await DraftAsync(w);
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoPlan, TryPostAsync(w.Huda, iep, "transition-plan/actions", Action("زيارة المدرسة", noraId, "2030-03-01")));

        JsonElement read = await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "NextStage", expectedDate = "2030-08-20" }, Version(iep)));
        Assert.True(IsShown(read, "transitionPlan") && HasEntry(read, "transitionPlan"));
        foreach (string type in new[] { "Inclusion", "VocationalTraining", "Work" })
        {
            read = await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type, expectedDate = "2030-08-20" }));
            Assert.Equal((type, "2030-08-20"), (Text(Plan(read), "type"), Text(Plan(read), "expectedDate")));
        }

        Assert.Equal([("transitionType", "VocationalTraining", "Work")], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));

        // Anyone from the staff of the branch, as for a support service. It gives them no access.
        await ReadAsync(TryPostAsync(w.Huda, iep, "transition-plan/actions", Action("زيارة المدرسة", noraId, "2030-03-01")));
        read = await ReadAsync(TryPostAsync(w.Huda, iep, "transition-plan/actions", Action("لقاء الأسرة", await HudaIdAsync(), "2030-02-01")));
        Assert.Equal([("لقاء الأسرة", "huda", "2030-02-01", false), ("زيارة المدرسة", "nora", "2030-03-01", false)], ActionsOf(read));
        Assert.Equal(["responsible", "dueDate"], ChangesOf((await HistoryAsync(w.Huda, iep))[0]).Select(c => c.Field));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, nora.GetAsync(TestApi.Url(IepUrl(Id(iep)))));

        string url = $"transition-plan/actions/{Id(Plan(read).GetProperty("actions")[1])}";
        read = await ReadAsync(TryPutAsync(w.Layla, iep, $"{url}/done", new { isDone = true }));
        JsonElement visit = Plan(read).GetProperty("actions")[1];
        Assert.Equal((true, "layla"), (Is(visit, "isDone"), NameOf(visit.GetProperty("doneBy"))));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("TransitionActionChanged", Text(line, "kind"));
        Assert.Equal([("done", "false", "true")], ChangesOf(line));

        // A second tick is no edit, and an edit leaves the tick.
        await ReadAsync(TryPutAsync(w.Huda, iep, $"{url}/done", new { isDone = true }));
        Assert.Equal(8, (await HistoryAsync(w.Huda, iep)).Length);
        read = await ReadAsync(TryPutAsync(w.Huda, iep, url, Action("زيارتان للمدرسة", noraId, "2030-01-15")));
        Assert.Equal([("زيارتان للمدرسة", "nora", "2030-01-15", true), ("لقاء الأسرة", "huda", "2030-02-01", false)], ActionsOf(read));
        read = await ReadAsync(TryPutAsync(w.Huda, iep, $"{url}/done", new { isDone = false }));
        Assert.True(IsNull(Plan(read).GetProperty("actions")[0], "doneBy"));

        await ReadAsync(TryDeleteAsync(w.Huda, iep, url));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.transition_plan.action_not_found", TryDeleteAsync(w.Huda, iep, url));
        read = await ReadAsync(TryDeleteAsync(w.Huda, iep, "transition-plan"));
        Assert.False(IsShown(read, "transitionPlan"));
        Assert.Empty(ActionsOf(read));
        line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(["transitionType", "expectedDate", "responsible", "dueDate"], ChangesOf(line).Select(c => c.Field));
        Assert.Equal("لقاء الأسرة", Text(line.GetProperty("changes")[2].GetProperty("of"), "value"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoPlan, TryDeleteAsync(w.Huda, iep, "transition-plan"));

        // It can be started again.
        await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "Work", expectedDate = "2031-01-01" }));
        Assert.Equal(12, await SectionEventsAsync("TransitionPlan"));
    }

    [Fact]
    public async Task ATransitionPlan_IsChecked()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { }), "type", "expectedDate");
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "Holiday", expectedDate = "2030-01-01" }), "type");
        await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "Work", expectedDate = "2030-01-01" }));

        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "transition-plan/actions", new { }), "description", "responsibleId", "dueDate");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "transition-plan/actions", Action(new string('a', 501), w.MohamedId, "2030-01-01")), "description");

        // Omar works in Jeddah.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.transition_plan.responsible_not_staff",
            TryPostAsync(w.Huda, iep, "transition-plan/actions", Action("زيارة", await Factory.UserIdAsync("omar@masara.test"), "2030-01-01")));
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, $"transition-plan/actions/{Guid.CreateVersion7()}/done", new { }), "isDone");
        Assert.Empty(ActionsOf(await OnlyIepAsync(w.Huda, w.Student)));
    }

    private static object Action(string description, Guid responsibleId, string dueDate) => new { description, responsibleId, dueDate };

    private static JsonElement Plan(JsonElement iep) => SectionOf(iep, "transitionPlan");

    private static (string?, string?, string?, bool)[] ActionsOf(JsonElement iep) =>
    [
        .. Plan(iep).GetProperty("actions").EnumerateArray()
            .Select(a => (Text(a, "description"), NameOf(a.GetProperty("responsible")), Text(a, "dueDate"), Is(a, "isDone"))),
    ];
}
