using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the behaviour plan of an IEP, with an entry for each target behaviour.</summary>
public sealed class BehaviourPlanTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string NotQuantity = "iep.behaviour_plan.objective_not_quantity";
    private const string MeasuresBehaviour = "iep.objectives.measures_behaviour";

    [Fact]
    public async Task AnEntry_IsAddedChangedAndRemoved_AndBringsTheSectionOnTheIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await TwoObjectivesAsync(w);
        (Guid model, Guid praise) = (await StrategyAsync(w, "MODEL"), await StrategyAsync(w, "PRAISE"));
        JsonElement iep = await DraftAsync(w);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        Guid says = Id(ObjectiveNamed(iep, "SAYS"));

        JsonElement read = await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([praise, model, praise], w.MohamedId, says), Version(iep)));

        Assert.True(IsShown(read, "behaviourPlan") && HasEntry(read, "behaviourPlan"));
        JsonElement entry = Assert.Single(Entries(read));
        Assert.Equal(("يصرخ في الصف", "Attention", "يرفع يده", "نتجاهل ثم نمدح"),
            (Text(entry, "behaviour"), Text(entry, "likelyReason"), Text(entry, "replacementBehaviour"), Text(entry, "whatToDo")));
        Assert.Equal(["Entry MODEL", "Entry PRAISE"], StrategiesOf(entry));
        Assert.Equal((w.MohamedId, says), (Id(entry.GetProperty("responsible")), Id(entry.GetProperty("objective"))));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("BehaviourAdded", Text(line, "kind"));
        Assert.Equal(["likelyReason", "strategies", "responsible", "replacementBehaviour", "whatToDo", "linkedObjective"], ChangesOf(line).Select(c => c.Field));
        Assert.All(line.GetProperty("changes").EnumerateArray(), c => Assert.Equal("يصرخ في الصف", Text(c.GetProperty("of"), "value")));

        // What it has stays, also a strategy that is no longer active and someone who left the care team.
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/teaching-strategies/{model}/deactivate", null, HttpStatusCode.OK);
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        string url = $"behaviour-plan/{Id(entry)}";
        read = await ReadAsync(TryPutAsync(w.Huda, iep, url, Entry([model], w.MohamedId, says, reason: "Sensory")));
        Assert.Equal(["Entry MODEL"], StrategiesOf(Assert.Single(Entries(read))));
        Assert.Equal(["likelyReason", "strategies"], ChangesOf((await HistoryAsync(w.Huda, iep))[0]).Select(c => c.Field));

        read = await ReadAsync(TryPutAsync(w.Layla, iep, url, Entry([model], ramiId, null, reason: "Sensory")));
        Assert.Equal(("rami", true), (NameOf(Entries(read)[0].GetProperty("responsible")), IsNull(Entries(read)[0], "objective")));

        read = await ReadAsync(TryDeleteAsync(w.Huda, iep, url));
        Assert.Empty(Entries(read));
        Assert.False(IsShown(read, "behaviourPlan"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.behaviour_plan.not_found", TryDeleteAsync(w.Huda, iep, url));
        Assert.Equal(4, await SectionEventsAsync("BehaviourPlan"));
        await DrainOutboxAsync();
        Assert.Equal(4, (await ToldAsync(rami, ServiceEditedKey)).Length);
    }

    [Fact]
    public async Task AnEntry_IsChecked()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", Teacher, Riyadh);
        await TwoObjectivesAsync(w);
        (Guid model, Guid closed) = (await StrategyAsync(w, "MODEL"), await StrategyAsync(w, "CLOSED"));
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/teaching-strategies/{closed}/deactivate", null, HttpStatusCode.OK);
        JsonElement iep = await DraftAsync(w);

        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", new { behaviour = " ", strategyIds = Array.Empty<Guid>() }),
            "behaviour", "likelyReason", "strategyIds", "responsibleId", "replacementBehaviour", "whatToDo");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], w.MohamedId, null, reason: "Anger")), "likelyReason");
        foreach (Guid strategy in new[] { closed, w.Entries.Speech })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.behaviour_plan.strategy_not_offered",
                TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model, strategy], w.MohamedId, null)));
        }

        // Nora works in the branch and is not on the care team. Huda is a Supervisor.
        foreach (Guid person in new[] { await Factory.UserIdAsync("nora@masara.test"), await HudaIdAsync() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.behaviour_plan.responsible_not_on_care_team",
                TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], person, null)));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotQuantity,
            TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], w.MohamedId, Id(ObjectiveNamed(iep, "LOOKS")))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.objectives.not_found",
            TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], w.MohamedId, Guid.CreateVersion7())));
        Assert.Single(await HistoryAsync(w.Huda, iep));
    }

    [Fact]
    public async Task AnObjectiveOfAnotherIep_IsRefused()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        Guid model = await StrategyAsync(w, "MODEL");
        JsonElement first = await DraftAsync(w);
        Guid says = Id(ObjectiveNamed(first, "SAYS"));
        await SetStatusAsync(Id(first), "Active");

        // A re-diagnosis gives the same student a Draft beside it.
        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental);
        await DrainOutboxAsync();
        JsonElement next = (await ListIepsAsync(w.Huda, w.Student)).Single(i => Text(i, "status") == "Draft");

        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.objectives.not_found",
            TryPostAsync(w.Huda, next, "behaviour-plan", Entry([model], w.MohamedId, says)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.objectives.not_found",
            TryPostAsync(w.Huda, next, "family-role/practices", Practice(says, "Read")));
    }

    [Fact]
    public async Task ALinkedObjective_StaysAQuantity_AndTheLinkGoesWithARemovedOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        Guid model = await StrategyAsync(w, "MODEL");
        JsonElement iep = await DraftAsync(w);
        JsonElement says = ObjectiveNamed(iep, "SAYS");
        JsonElement read = await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], w.MohamedId, Id(says))));
        string url = $"behaviour-plan/{Id(Entries(read)[0])}";

        // Mohamed is responsible for the objective, and is refused too. Everything else of it can change.
        foreach (HttpClient client in new[] { w.Huda, w.Mohamed })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, MeasuresBehaviour, TryRatingAsync(client));
        }

        await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, says, o => o["target"] = 25));

        await ReadAsync(TryPutAsync(w.Huda, iep, url, Entry([model], w.MohamedId, null)));
        await ReadAsync(TryRatingAsync(w.Huda));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotQuantity, TryPutAsync(w.Huda, iep, url, Entry([model], w.MohamedId, Id(says))));
        await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, says, _ => { }));
        await ReadAsync(TryPutAsync(w.Huda, iep, url, Entry([model], w.MohamedId, Id(says))));

        read = await ReadAsync(TryRemoveAsync(w.Huda, iep, says));
        Assert.True(IsNull(Assert.Single(Entries(read)), "objective"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("ObjectiveRemoved", Text(line, "kind"));
        Assert.Contains(("linkedObjective", "Entry SAYS", null), ChangesOf(line));

        Task<HttpResponseMessage> TryRatingAsync(HttpClient client) => TryEditObjectiveAsync(client, iep, says, o =>
        {
            (o["measurementType"], o["target"]) = ("Rating", 8);
            (o["unit"], o["direction"]) = (null, null);
        });
    }

    [Fact]
    public async Task ALinkedObjectiveThatIsStopped_StaysLinked_AndNoNewEntryTakesIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        Guid model = await StrategyAsync(w, "MODEL");
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");
        JsonElement says = ObjectiveNamed(iep, "SAYS");
        JsonElement read = await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], w.MohamedId, Id(says))));

        await ReadAsync(TryStopAsync(w.Huda, iep, says));

        // The entry can still be saved with it.
        read = await ReadAsync(TryPutAsync(w.Huda, iep, $"behaviour-plan/{Id(Entries(read)[0])}", Entry([model], w.MohamedId, Id(says), reason: "Avoidance")));
        Assert.Equal((Id(says), "Stopped"), (Id(Entries(read)[0].GetProperty("objective")), Text(Entries(read)[0].GetProperty("objective"), "status")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.read_only",
            TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], w.MohamedId, Id(says))));
    }

    [Fact]
    public async Task ALinkAndAnotherMeasurementTypeAtOnce_TheSecondIsRefused()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        Guid model = await StrategyAsync(w, "MODEL");
        JsonElement iep = await DraftAsync(w);
        JsonElement says = ObjectiveNamed(iep, "SAYS");

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], w.MohamedId, Id(says))),
            () => TryEditObjectiveAsync(w.Layla, iep, says, o => (o["measurementType"], o["target"], o["unit"], o["direction"]) = ("Rating", 8, null, null)));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, MeasuresBehaviour, Task.FromResult(answers[1]));
    }

    [Fact]
    public async Task AStrategyOfTheBehaviourPlan_CannotBeDeletedInTheCatalog()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid model = await StrategyAsync(w, "MODEL");
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", Entry([model], w.MohamedId, null)));

        JsonElement refused = await SendAsync(w.Layla, HttpMethod.Delete, $"{Catalog}/teaching-strategies/{model}", null, HttpStatusCode.Conflict);

        Assert.Contains(refused.GetProperty("usage").EnumerateArray(), u => Text(u, "kind") == "iep.ieps" && Number(u, "count") == 1);
    }

    private static object Entry(Guid[] strategyIds, Guid responsibleId, Guid? objectiveId, string reason = "Attention") => new
    {
        behaviour = " يصرخ في الصف ", likelyReason = reason, strategyIds, responsibleId, replacementBehaviour = "يرفع يده", whatToDo = "نتجاهل ثم نمدح", objectiveId,
    };

    private static JsonElement[] Entries(JsonElement iep) => [.. SectionOf(iep, "behaviourPlan").GetProperty("entries").EnumerateArray()];

    private static string[] StrategiesOf(JsonElement entry) => [.. entry.GetProperty("strategies").EnumerateArray().Select(s => Text(s, "nameEn")!)];
}
