using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 85: which objectives of the current IEP are offered for the next one, and what comes along with one that is taken.
/// LOOKS is a rating with a family activity, and SAYS a quantity.</summary>
public sealed class CarryOverObjectiveTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string Mastered = "iep.carry_over.mastered";
    private const string Pending = "iep.carry_over.pending";
    private const string Replaced = "iep.carry_over.replaced";
    private const string AlreadyAdded = "iep.objectives.already_added";

    [Fact]
    public async Task ObjectivesThatAreNotMastered_AreOffered_AndAStoppedOneIsNotTicked()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        iep = await ReadAsync(TryCorrectBaselineAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), 7, InDays(0)));
        iep = await ReadAsync(TryStopAsync(w.Huda, iep, ObjectiveNamed(iep, "SAYS")));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);

        JsonElement offer = await OfferedAsync(w.Huda, next);

        // The Pending one is not offered, and its point waits on the next IEP.
        Assert.Equal((Id(iep), true), (Id(offer.GetProperty("preparedFrom")), IsNull(offer, "objectivesChosenAt")));
        Assert.Equal([("Entry LOOKS", "NotStarted", true), ("Entry SAYS", "Stopped", false)], TickedIn(offer));
        Assert.Equal(["Entry NAME"], Uncovered(next));
        (JsonElement looks, JsonElement says) = (Objectives(offer)[0], Objectives(offer)[1]);
        Assert.Equal((7m, InDays(0)), (NumberOf(looks, "baseline"), Text(looks, "baselineOn")));
        Assert.Equal(w.MohamedId, Id(looks.GetProperty("responsible")));
        Assert.Equal(["Entry EYE"], looks.GetProperty("points").EnumerateArray().Select(p => Text(p, "en")));
        Assert.Equal("لم يعد مناسبا.", Text(says.GetProperty("stop"), "reason"));

        // It is read as things are now: what is mastered or approved since the Draft was made counts.
        await MasterAsync(w, iep, looks);
        await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep)));
        Assert.Equal([("Tells a story", "NotStarted", true), ("Entry SAYS", "Stopped", false)], TickedIn(await OfferedAsync(w.Huda, next)));

        // Once it is reopened it can go on again.
        await ReadAsync(TryReopenObjectiveAsync(w.Huda, iep, looks));
        Assert.Contains(("Entry LOOKS", "InProgress", true), TickedIn(await OfferedAsync(w.Huda, next)));
        await MasterAsync(w, iep, looks);

        // An objective that was stopped and is on the IEP again is offered once.
        iep = await ReadAsync(TryAddObjectiveAsync(w.Huda, iep, Id(says, "catalogObjectiveId", iep), ["Entry WORDS"]));
        Assert.Equal([("Entry SAYS", "NotStarted", true), ("Tells a story", "NotStarted", true)], TickedIn(await OfferedAsync(w.Huda, next)).Order());
        await AssertRefusedAsync(HttpStatusCode.Conflict, Replaced, TryTakeAsync(w.Huda, next, Id(says)));
    }

    [Fact]
    public async Task OnlyTheOnesThatWereTicked_AreAdded_WithWhereTheyCameFrom_AndMoreCanFollow()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await DraftAsync(w);
        iep = await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), o => (o["target"], o["priority"]) = (8, 5)));
        await ReadAsync(TryAddSectionAsync(w.Huda, iep, "FamilyRole"));
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "family-role/practices", Practice(Id(ObjectiveNamed(iep, "SAYS")), "Read together")));
        iep = await ActivateAsync(w, iep);
        iep = await ReadAsync(TryCorrectBaselineAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), 7, InDays(0)));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        iep = await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep)));
        (JsonElement looks, JsonElement says, JsonElement own) = (ObjectiveNamed(iep, "LOOKS"), ObjectiveNamed(iep, "SAYS"), Own(iep));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);

        // Objectives without a rule of their own go by the default one of the IEP they are on.
        await ReadAsync(TryPutAsync(w.Huda, next, "settings", SettingsWith(next, s => s["masteryRule"] = JsonSerializer.SerializeToNode(new { sessions = 2, consecutive = false }))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryTakeAsync(w.Huda, next, 1, Id(looks)));

        JsonElement read = await ReadAsync(TryTakeAsync(w.Huda, next, Id(looks), Id(own)));

        JsonElement taken = ObjectiveNamed(read, "LOOKS");
        Assert.NotEqual(Id(looks), Id(taken));
        foreach (string same in new[] { "catalogObjectiveId", "sourceDiagnoses", "measurementType", "suggestedStrategy", "suggestedFamilyActivity", "condition", "criterion" })
        {
            Assert.Equal(looks.GetProperty(same).GetRawText(), taken.GetProperty(same).GetRawText());
        }

        Assert.Equal((7m, InDays(0), true, 8m, 5), (NumberOf(taken, "baseline"), Text(taken, "baselineOn"), Is(taken, "isBaselineCorrected"), NumberOf(taken, "target"), Number(taken, "priority")));
        Assert.Equal((w.MohamedId, true), (Id(taken.GetProperty("responsible")), IsNull(taken, "status")));
        Assert.Equal((2, false), MasteryOf(taken));
        Assert.Equal(["Entry EYE"], Points(taken));
        Assert.Equal(["Entry NAME"], Points(Own(read)));
        Assert.Equal(("Approved", false), (StateOf(Own(read)), Is(Own(read), "isPending")));
        Assert.Empty(Uncovered(read));

        // SAYS was not ticked, so neither it nor its point is there.
        Assert.Equal(2, ObjectivesOf(read).Length);
        Assert.Equal([("Entry LOOKS", "Look at him", true)], PracticedIn(read));
        Assert.False(IsNull(read.GetProperty("carriedOver"), "objectivesChosenAt"));
        JsonElement line = (await HistoryAsync(w.Huda, next))[0];
        Assert.Equal(("ObjectivesCarriedOver", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Contains(("objective", null, "Entry LOOKS"), ChangesOf(line));

        // The offer stays, and says what is there already.
        Assert.Equal(["Entry SAYS"], Objectives(await OfferedAsync(w.Huda, next)).Where(o => IsNull(o, "objectiveId")).Select(o => Text(o.GetProperty("performance"), "en")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, TryTakeAsync(w.Huda, next, Id(looks)));
        read = await ReadAsync(TryTakeAsync(w.Layla, next, Id(says)));
        Assert.Contains(("Entry SAYS", "Read together", false), PracticedIn(read));

        // One that is taken off can be taken again. Nothing of all this shows on the current one.
        await ReadAsync(TryRemoveAsync(w.Huda, next, ObjectiveNamed(read, "LOOKS")));
        await ReadAsync(TryTakeAsync(w.Huda, next, Id(looks)));
        JsonElement current = await GetAsync(w.Huda, IepUrl(Id(iep)));
        Assert.Equal((looks.GetRawText(), Version(iep)), (ObjectiveNamed(current, "LOOKS").GetRawText(), Version(current)));
    }

    [Fact]
    public async Task WhatCannotGoOn_IsRefused_AndThenNothingIsTaken()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);
        await MasterAsync(w, iep, ObjectiveNamed(iep, "SAYS"));
        Guid looks = Id(ObjectiveNamed(iep, "LOOKS"));

        await AssertInvalidAsync(TryPostAsync(w.Huda, next, "carry-over", new { }), "objectiveIds");
        await AssertRefusedAsync(HttpStatusCode.Conflict, Mastered, TryTakeAsync(w.Huda, next, looks, Id(ObjectiveNamed(iep, "SAYS"))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Pending, TryTakeAsync(w.Huda, next, looks, Id(Own(iep))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.objectives.not_found", TryTakeAsync(w.Huda, next, looks, Guid.CreateVersion7()));
        Assert.Empty(ObjectivesOf(await GetAsync(w.Huda, IepUrl(Id(next)))));

        // The current one is no Draft.
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.carry_over.draft_only", TryTakeAsync(w.Huda, iep, looks));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.carry_over.draft_only", w.Huda.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/carry-over")));
    }

    [Fact]
    public async Task ChoosingNone_IsAnAnswerToo_AndIsAskedOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement next = await PrepareNextAsync(w.Huda, await ActivateAsync(w, await DraftAsync(w)));

        JsonElement read = await ReadAsync(TryTakeAsync(w.Huda, next));

        Assert.Empty(ObjectivesOf(read));
        string? chosenAt = Text(read.GetProperty("carriedOver"), "objectivesChosenAt");
        Assert.NotNull(chosenAt);
        JsonElement[] lines = await HistoryAsync(w.Huda, next);
        Assert.Equal(["ObjectivesCarriedOver", "Created"], lines.Select(l => Text(l, "kind")));
        Assert.Empty(ChangesOf(lines[0]));

        // The same once more changes nothing.
        JsonElement again = await ReadAsync(TryTakeAsync(w.Layla, next));
        Assert.Equal((Version(read), chosenAt), (Version(again), Text(again.GetProperty("carriedOver"), "objectivesChosenAt")));
    }

    [Fact]
    public async Task AResponsiblePersonWithoutAccess_AndAPointThatHasAnotherObjective_StayBehind()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        await TwoObjectivesAsync(w);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);

        // The point of the Pending one gets another objective on the next IEP, before that one is approved on the current IEP.
        next = await ReadAsync(TryWriteAsync(rami, next, ["Entry NAME"], Words(new { en = "Says his name" })));
        iep = await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep)));
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);

        JsonElement read = await ReadAsync(TryTakeAsync(w.Huda, next, Id(Own(iep)), Id(ObjectiveNamed(iep, "LOOKS"))));

        Assert.Empty(Points(Own(read)));
        Assert.Equal(["Entry NAME"], Points(Own(read, "Says his name")));
        Assert.True(IsNull(Own(read), "responsible") && IsNull(ObjectiveNamed(read, "LOOKS"), "responsible"));
    }

    [Fact]
    public async Task TwoWhoTakeTheSameAtOnce_AddItOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);
        Guid looks = Id(ObjectiveNamed(iep, "LOOKS"));

        HttpResponseMessage[] answers = await InTurnAsync(w, () => TryTakeAsync(w.Huda, next, looks), () => TryTakeAsync(w.Layla, next, looks));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, Task.FromResult(answers[1]));
    }

    private static Task<JsonElement> OfferedAsync(HttpClient client, JsonElement next) => GetAsync(client, $"{IepUrl(Id(next))}/carry-over");

    private static Task<HttpResponseMessage> TryTakeAsync(HttpClient client, JsonElement next, params Guid[] objectiveIds) =>
        TryPostAsync(client, next, "carry-over", new { objectiveIds });

    private static Task<HttpResponseMessage> TryTakeAsync(HttpClient client, JsonElement next, uint version, params Guid[] objectiveIds) =>
        TryPostAsync(client, next, "carry-over", new { objectiveIds }, version);

    private static JsonElement[] Objectives(JsonElement offer) => [.. offer.GetProperty("objectives").EnumerateArray()];

    private static (string?, string?, bool)[] TickedIn(JsonElement offer) =>
        [.. Objectives(offer).Select(o => (Text(o.GetProperty("performance"), "en"), Text(o, "status"), Is(o, "isTicked")))];

    /// <summary>The entry of the catalog of an objective in the offer, as the IEP has it.</summary>
    private static Guid Id(JsonElement offered, string property, JsonElement iep) =>
        ObjectivesOf(iep).Single(o => Id(o) == Id(offered)).GetProperty(property).GetGuid();

    private static Task MasterAsync(SectionWorld w, JsonElement iep, JsonElement objective) =>
        ReadAsync(TryMasterAsync(w.Huda, iep, objective, "يتقن المهارة في البيت."));
}
