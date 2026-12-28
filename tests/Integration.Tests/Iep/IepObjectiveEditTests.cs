using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 79: editing an objective of an IEP, who may, its responsible person, its baseline and stopping
/// it.</summary>
public sealed class IepObjectiveEditTests(ApiFactory factory) : IepTestBase(factory)
{
    private const string NotYoursObjective = "iep.objectives.not_yours";
    private const string ReadOnly = "iep.objectives.read_only";
    private const string IepSupervisorOnly = "iep.ieps.supervisor_only";
    private const string ObjectiveNotFound = "iep.objectives.not_found";

    [Fact]
    public async Task HowAnObjectiveIsMeasured_CanBeChanged_AndTheBaselineIsReadAgain()
    {
        using SectionWorld w = await SectionWorldAsync();
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);
        Assert.Equal(("Rating", 6m), (Text(looks, "measurementType"), NumberOf(looks, "baseline")));

        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, looks, v =>
        {
            v["measurementType"] = "PercentCorrect";
            v["target"] = 80;
        }));
        looks = ObjectiveNamed(iep, "LOOKS");
        Assert.Equal((60m, 80m, 5m), (NumberOf(looks, "baseline"), NumberOf(looks, "target"), NumberOf(looks, "minimumAttempts")));
        Assert.True(IsNull(looks, "trials"));

        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, looks, v => (v["trials"], v["minimumAttempts"]) = (10, 8)));
        looks = ObjectiveNamed(iep, "LOOKS");
        Assert.Equal((10m, 8m), (NumberOf(looks, "trials"), NumberOf(looks, "minimumAttempts")));

        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, looks, v =>
        {
            v["measurementType"] = "Quantity";
            v["target"] = 3.5;
            v["unit"] = new JsonObject { ["ar"] = " مرة ", ["en"] = "times" };
            v["direction"] = "LowerIsBetter";
            (v["trials"], v["minimumAttempts"]) = (null, null);
        }));
        looks = ObjectiveNamed(iep, "LOOKS");
        Assert.Equal((3.5m, "LowerIsBetter"), (NumberOf(looks, "target"), Text(looks, "direction")));
        Assert.Equal(("مرة", "times"), Both(looks.GetProperty("unit")));

        // The point is a rating, which says nothing in times.
        Assert.True(IsNull(looks, "baseline") && IsNull(looks, "baselineOn") && IsNull(looks, "minimumAttempts"));

        JsonElement[] history = await HistoryAsync(w.Huda, iep);
        Assert.Equal(["ObjectiveChanged", "ObjectiveChanged", "ObjectiveChanged"], history.Take(3).Select(h => Text(h, "kind")));
        Assert.Equal([("trials", null, "10"), ("minimumAttempts", "5", "8")], ChangesOf(history[1]));
        Assert.Contains(("measurementType", "Rating", "PercentCorrect"), ChangesOf(history[2]));
        Assert.Contains(("baseline", "6", "60"), ChangesOf(history[2]));
        Assert.All(history[2].GetProperty("changes").EnumerateArray(), c => Assert.Equal("Entry LOOKS", Text(c.GetProperty("of"), "en")));
    }

    [Fact]
    public async Task TheMasteryRule_TheStrategy_AndThePriority_CanBeChanged_AndWhatStaysIsNoEdit()
    {
        using SectionWorld w = await SectionWorldAsync();
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);
        Guid strategy = await EntryAsync(w, "teaching-strategies", "MODEL");
        Assert.Equal(Version(iep), Version(await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, looks, _ => { }))));

        iep = await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, looks, v =>
        {
            v["masteryRule"] = new JsonObject { ["sessions"] = 5, ["consecutive"] = false };
            v["strategyId"] = strategy;
            v["priority"] = 9;
        }));

        looks = ObjectiveNamed(iep, "LOOKS");
        Assert.Equal((5, false), MasteryOf(looks));
        Assert.Equal(("MODEL", 9), (Text(looks.GetProperty("suggestedStrategy"), "code"), looks.GetProperty("priority").GetInt32()));
        Assert.Equal(
            [("masteryRule.sessions", "3", "5"), ("masteryRule.consecutive", "true", "false"), ("strategy", null, "Entry MODEL"), ("priority", "2", "9")],
            ChangesOf((await HistoryAsync(w.Huda, iep))[0]));

        // It has a rule of its own now, which the default rule of the IEP leaves as it is.
        iep = await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => s["masteryRule"]!["sessions"] = 7)));
        Assert.Equal((5, false), MasteryOf(ObjectiveNamed(iep, "LOOKS")));

        // A strategy that is no longer active stays, and is not picked anew.
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/teaching-strategies/{strategy}/deactivate", null, HttpStatusCode.OK);
        iep = await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), v => v["priority"] = 1));
        iep = await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), v => v["strategyId"] = null));
        Assert.True(IsNull(ObjectiveNamed(iep, "LOOKS"), "suggestedStrategy"));
        foreach (Guid wrong in new[] { strategy, w.Entries.Eye, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.objectives.strategy_not_offered",
                TryEditObjectiveAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), v => v["strategyId"] = wrong));
        }
    }

    [Fact]
    public async Task ThePointsAnObjectiveCovers_CanBeChanged_AndTheBaselineFollows_UnlessItWasCorrected()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Guid goal = await GoalAsync(w);
        await ReadAsync(TryAddObjectiveAsync(w.Huda, iep, await ObjectiveAsync(w, "SAYS", goal, [w.Entries.Words]), ["Entry WORDS"]));
        iep = await ReadAsync(TryAddObjectiveAsync(w.Huda, iep, await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye, w.Entries.Name]), ["Entry EYE"]));

        iep = await ReadAsync(CoverAsync("Entry EYE", "Entry NAME"));
        Assert.Equal(["Entry NAME", "Entry EYE"], Points(ObjectiveNamed(iep, "LOOKS")));
        Assert.Equal(3m, NumberOf(ObjectiveNamed(iep, "LOOKS"), "baseline"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal([("points", "Entry EYE", "Entry NAME\nEntry EYE"), ("baseline", "6", "3")], ChangesOf(line));

        // One of another objective, and one that it is not linked to in the catalog.
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.points.has_objective", CoverAsync("Entry EYE", "Entry WORDS"));
        await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, ObjectiveNamed(iep, "SAYS"), v => v["pointIds"] = new JsonArray()));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.objectives.not_for_points", CoverAsync("Entry EYE", "Entry WORDS"));

        iep = await ReadAsync(CoverAsync("Entry NAME"));
        Assert.Equal(0m, NumberOf(ObjectiveNamed(iep, "LOOKS"), "baseline"));
        Assert.Equal(["Entry EYE", "Entry WORDS"], Uncovered(iep));

        iep = await ReadAsync(TryCorrectBaselineAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), 4.5m, "2026-01-10"));
        iep = await ReadAsync(CoverAsync("Entry EYE", "Entry NAME"));
        Assert.Equal((4.5m, true), (NumberOf(ObjectiveNamed(iep, "LOOKS"), "baseline"), Is(ObjectiveNamed(iep, "LOOKS"), "isBaselineCorrected")));

        // In another measure the corrected number means nothing.
        iep = await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), v => (v["measurementType"], v["target"]) = ("PercentCorrect", 90)));
        Assert.Equal((30m, false), (NumberOf(ObjectiveNamed(iep, "LOOKS"), "baseline"), Is(ObjectiveNamed(iep, "LOOKS"), "isBaselineCorrected")));

        Task<HttpResponseMessage> CoverAsync(params string[] points) => TryEditObjectiveAsync(
            w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), v => v["pointIds"] = new JsonArray([.. PointIds(iep, points).Select(p => (JsonNode)p)]));
    }

    [Fact]
    public async Task ValuesThatDoNotFitTheMeasurementType_AreRefused()
    {
        using SectionWorld w = await SectionWorldAsync();
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);

        (string Field, Action<JsonObject> Change)[] wrong =
        [
            ("measurementType", v => v["measurementType"] = "Stars"),
            ("measurementType", v => v.Remove("measurementType")),
            ("target", v => v["target"] = null),
            ("target", v => v["target"] = 11),
            ("target", v => v["target"] = 7.5),
            ("direction", v => v["direction"] = "HigherIsBetter"),
            ("minimumAttempts", v => v["minimumAttempts"] = 5),
            ("masteryRule", v => v["masteryRule"] = null),
            ("masteryRule.sessions", v => v["masteryRule"]!["sessions"] = 0),
            ("priority", v => v["priority"] = 0),
            ("pointIds", v => v.Remove("pointIds")),
            ("unit", v => (v["measurementType"], v["direction"]) = ("Quantity", "HigherIsBetter")),
            ("unit.en", v => (v["measurementType"], v["direction"], v["unit"]) = ("Quantity", "HigherIsBetter", new JsonObject { ["ar"] = "مرة" })),
            ("direction", v => (v["measurementType"], v["unit"]) = ("Quantity", new JsonObject { ["ar"] = "مرة", ["en"] = "times" })),
            ("target", v => (v["measurementType"], v["target"]) = ("PercentCorrect", 101)),
            ("minimumAttempts", v => (v["measurementType"], v["minimumAttempts"]) = ("PercentCorrect", 0)),
            ("trials", v => (v["measurementType"], v["trials"]) = ("PercentCorrect", 4)),
        ];
        foreach ((string field, Action<JsonObject> change) in wrong)
        {
            await AssertInvalidAsync(TryEditObjectiveAsync(w.Huda, iep, looks, change), $"objective.{field}");
        }

        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, $"objectives/{Id(looks)}", new { }), "objective");
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryGiveToOverAsync(w, iep, looks));
        Assert.Equal((await OnlyIepAsync(w.Huda, w.Student)).GetRawText(), iep.GetRawText());
    }

    [Fact]
    public async Task AnotherTargetOnAnActiveIep_NeedsAReason_WhichTheHistoryKeeps_AndNothingElseAsksForOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);

        // On the Draft nothing is asked, and what is sent is not kept.
        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, looks, v => v["target"] = 9, reason: null));
        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, ObjectiveNamed(iep, "LOOKS"), v => v["target"] = 8, "على المسودة."));
        Assert.Equal([("target", "9", "8")], await LastChangesAsync());

        iep = await ActivateAsync(w, iep);
        looks = ObjectiveNamed(iep, "LOOKS");
        string before = iep.GetRawText();
        foreach (HttpClient client in new[] { w.Mohamed, w.Huda })
        {
            foreach (string? reason in new[] { null, " ", new string('a', 2001) })
            {
                await AssertInvalidAsync(TryEditObjectiveAsync(client, iep, looks, v => v["target"] = 9, reason), "reason");
            }
        }

        Assert.Equal(before, (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());

        // The target stays as it is.
        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, looks, v => v["priority"] = 7, reason: null));
        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, looks, v => v["priority"] = 8, "لا يلزم."));
        Assert.Equal([("priority", "7", "8")], await LastChangesAsync());

        iep = await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, ObjectiveNamed(iep, "LOOKS"), v => v["target"] = 9, $" {TargetReason} "));
        Assert.Equal([("target", "8", "9"), ("reason", null, TargetReason)], await LastChangesAsync());

        // In another measure the two numbers cannot be compared, and a report does not call it a change of the target.
        await ReadAsync(TryEditObjectiveAsync(
            w.Mohamed, iep, ObjectiveNamed(iep, "LOOKS"), v => (v["measurementType"], v["target"]) = ("PercentCorrect", 80), reason: null));
        Assert.DoesNotContain(await LastChangesAsync(), c => c.Field == "reason");

        // Nor is a Pending objective in a report.
        iep = await ReadAsync(TryWriteForAsync(
            w.Mohamed, iep, new { wording = Words(), pointIds = Array.Empty<Guid>(), domainId = await DomainAsync(w) }));
        await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, Own(iep), v => v["target"] = 7, reason: null));

        async Task<(string? Field, string? Before, string? After)[]> LastChangesAsync() => ChangesOf((await HistoryAsync(w.Huda, iep))[0]);
    }

    [Fact]
    public async Task ACareTeamMember_ChangesOnlyTheObjectivesTheyAreResponsibleFor_AndTheOtherReadersNone()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);
        Guid ramiId = await Factory.UserIdAsync("rami@masara.test");

        // Not on the care team yet.
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryEditObjectiveAsync(rami, iep, looks, v => v["priority"] = 5));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.objectives.responsible_without_access", TryGiveToAsync(w.Huda, iep, looks, ramiId));
        await JoinCareTeamAsync(w.World, "rami@masara.test");

        Assert.Equal((true, false, false, false), await MayAsync(w.Mohamed));
        Assert.Equal((false, false, false, false), await MayAsync(rami));
        Assert.Equal((true, true, true, false), await MayAsync(w.Huda));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYoursObjective, TryEditObjectiveAsync(rami, iep, looks, v => v["priority"] = 5));
        foreach (HttpClient reader in new[] { sara, coordinator, w.Ahmed })
        {
            Assert.Equal((false, false, false, false), await MayAsync(reader));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryEditObjectiveAsync(reader, iep, looks, v => v["priority"] = 5));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryEditObjectiveAsync(w.Omar, iep, looks, v => v["priority"] = 5));
        await ReadAsync(TryEditObjectiveAsync(w.Mohamed, iep, looks, v => v["priority"] = 5));
        await ReadAsync(TryEditObjectiveAsync(w.Layla, iep, looks, v => v["priority"] = 6));

        // Only a Supervisor does the rest, also for who is responsible.
        iep = await ActivateAsync(w, iep);
        foreach (HttpClient reader in new[] { w.Mohamed, rami, sara, coordinator, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryGiveToAsync(reader, iep, looks, ramiId));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryCorrectBaselineAsync(reader, iep, looks, 5, "2026-01-10"));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryStopAsync(reader, iep, looks));
        }

        // Rami takes over, and Mohamed only reads it.
        iep = await ReadAsync(TryGiveToAsync(w.Huda, iep, looks, ramiId));
        Assert.Equal(ramiId, Id(ObjectiveNamed(iep, "LOOKS").GetProperty("responsible")));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("ResponsibleChanged", Text(line, "kind"));
        Assert.Equal("responsible", Assert.Single(ChangesOf(line)).Field);
        Assert.Equal((false, false, false, false), await MayAsync(w.Mohamed));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYoursObjective, TryEditObjectiveAsync(w.Mohamed, iep, looks, v => v["priority"] = 7));
        await ReadAsync(TryEditObjectiveAsync(rami, iep, looks, v => v["priority"] = 7));
        await AssertInvalidAsync(TryGiveToAsync(w.Huda, iep, looks, null), "userId");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.objectives.responsible_without_access", TryGiveToAsync(w.Huda, iep, looks, await HudaIdAsync()));

        async Task<(bool Edit, bool Responsible, bool Baseline, bool Stop)> MayAsync(HttpClient client)
        {
            JsonElement o = ObjectiveNamed(await OnlyIepAsync(client, w.Student), "LOOKS");
            return (Is(o, "canEdit"), Is(o, "canChangeResponsible"), Is(o, "canCorrectBaseline"), Is(o, "canStop"));
        }
    }

    [Fact]
    public async Task ASupervisorCorrectsABaseline_WithAReason()
    {
        using SectionWorld w = await SectionWorldAsync();
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);

        await AssertInvalidAsync(TryCorrectBaselineAsync(w.Huda, iep, looks, 5, InDays(0), reason: " "), "reason");
        await AssertInvalidAsync(TryCorrectBaselineAsync(w.Huda, iep, looks, null, null), "baseline", "baselineOn");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.objectives.baseline_out_of_range", TryCorrectBaselineAsync(w.Huda, iep, looks, 10.5m, InDays(0)));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.objectives.baseline_in_future", TryCorrectBaselineAsync(w.Huda, iep, looks, 5, InDays(1)));

        iep = await ReadAsync(TryCorrectBaselineAsync(w.Huda, iep, looks, 5, InDays(0), " أعيد القياس. "));

        looks = ObjectiveNamed(iep, "LOOKS");
        Assert.Equal((5m, InDays(0), true), (NumberOf(looks, "baseline"), Text(looks, "baselineOn"), Is(looks, "isBaselineCorrected")));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal(("BaselineCorrected", "huda"), (Text(line, "kind"), Text(line.GetProperty("by"), "fullName")));
        Assert.Equal([("baseline", "6", "5"), ("reason", null, "أعيد القياس.")], ChangesOf(line));

        // The member who works on it is told.
        await DrainOutboxAsync();
        Assert.NotEmpty(await ToldAsync(w.Mohamed, "iep.edited"));
    }

    [Fact]
    public async Task AStoppedObjective_StaysReadOnly_AndItsPointCanGetAnotherOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);
        Assert.True(IsNull(looks, "status"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.stop_active_only", TryStopAsync(w.Huda, iep, looks));
        iep = await ActivateAsync(w, iep);
        Assert.Equal(("NotStarted", true), (Text(ObjectiveNamed(iep, "LOOKS"), "status"), Is(ObjectiveNamed(iep, "LOOKS"), "canStop")));
        await AssertInvalidAsync(TryStopAsync(w.Huda, iep, looks, " "), "reason");

        iep = await ReadAsync(TryStopAsync(w.Huda, iep, looks));

        JsonElement stopped = Assert.Single(ObjectivesOf(iep));
        Assert.Equal(("Stopped", "لم يعد مناسبا.", "huda"),
            (Text(stopped, "status"), Text(stopped.GetProperty("stop"), "reason"), Text(stopped.GetProperty("stop").GetProperty("by"), "fullName")));
        Assert.False(Is(stopped, "canEdit") || Is(stopped, "canChangeResponsible") || Is(stopped, "canCorrectBaseline") || Is(stopped, "canStop"));
        Assert.Equal(["Entry EYE"], Points(stopped));
        Assert.Equal(0, Assert.Single(iep.GetProperty("careTeam").EnumerateArray()).GetProperty("responsibleFor").GetInt32());
        Assert.Equal([("status", "NotStarted", "Stopped"), ("reason", null, "لم يعد مناسبا.")], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
        await AssertReadOnlyAsync(w, iep, stopped);

        // The same objective again, measured in another way.
        iep = await ReadAsync(TryAddObjectiveAsync(w.Mohamed, iep, looks.GetProperty("catalogObjectiveId").GetGuid(), ["Entry EYE"]));
        Assert.Equal(["NotStarted", "Stopped"], ObjectivesOf(iep).Select(o => Text(o, "status")));
        Assert.All(ObjectivesOf(iep), o => Assert.Equal(["Entry EYE"], Points(o)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.already_added",
            TryAddObjectiveAsync(w.Mohamed, iep, looks.GetProperty("catalogObjectiveId").GetGuid(), []));
    }

    [Fact]
    public async Task AWronglyAddedObjective_IsRemovedFromADraft_ByASupervisorOrWhoIsResponsible()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYoursObjective, TryRemoveAsync(rami, iep, looks));
        foreach (HttpClient reader in new[] { sara, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryRemoveAsync(reader, iep, looks));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryRemoveAsync(w.Omar, iep, looks));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryRemoveAsync(w.Mohamed, iep, looks, Version(iep) + 1));
        Assert.Equal("Mohamed, Huda", await WhoMayRemoveAsync());

        iep = await ReadAsync(TryRemoveAsync(w.Mohamed, iep, looks, Version(iep)));

        Assert.Empty(ObjectivesOf(iep));
        Assert.Equal("Pick", Text(PointNamed(iep, "Entry EYE"), "waitsFor"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("ObjectiveRemoved", w.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("objective", "Entry LOOKS", null), ("points", "Entry EYE", null)], ChangesOf(line));
        await AssertRefusedAsync(HttpStatusCode.NotFound, ObjectiveNotFound, TryRemoveAsync(w.Huda, iep, looks));
        await DrainOutboxAsync();
        Assert.NotEmpty(await ToldAsync(rami, "iep.edited"));

        // The same one can be added again. On an Active IEP it is stopped instead.
        iep = await ReadAsync(TryAddObjectiveAsync(w.Mohamed, iep, looks.GetProperty("catalogObjectiveId").GetGuid(), ["Entry EYE"]));
        await ActivateAsync(w, iep);
        Assert.Empty(await WhoMayRemoveAsync());
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.remove_draft_only", TryRemoveAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.remove_draft_only", TryRemoveAsync(w.Mohamed, iep, ObjectiveNamed(iep, "LOOKS")));

        async Task<string> WhoMayRemoveAsync()
        {
            List<string> may = [];
            foreach ((string name, HttpClient client) in new[] { ("Mohamed", w.Mohamed), ("Huda", w.Huda), ("Rami", rami), ("Sara", sara) })
            {
                if (Is(ObjectiveNamed(await OnlyIepAsync(client, w.Student), "LOOKS"), "canRemove"))
                {
                    may.Add(name);
                }
            }

            return string.Join(", ", may);
        }
    }

    [Fact]
    public async Task AMasteredObjective_IsReadOnly()
    {
        using SectionWorld w = await SectionWorldAsync();
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);
        await ActivateAsync(w, iep);
        await ReadAsync(TryMasterAsync(w.Huda, iep, looks, "يتقن المهارة في البيت."));

        await AssertReadOnlyAsync(w, await OnlyIepAsync(w.Huda, w.Student), looks);
        Assert.Equal("Mastered", Text(Assert.Single(ObjectivesOf(await OnlyIepAsync(w.Huda, w.Student))), "status"));
    }

    [Fact]
    public async Task OnAnIepThatIsNoLongerOpen_NoObjectiveChanges_AndAnUnknownOneIsNotFound()
    {
        using SectionWorld w = await SectionWorldAsync();
        (JsonElement iep, JsonElement looks) = await WithLooksAsync(w);
        await AssertRefusedAsync(HttpStatusCode.NotFound, ObjectiveNotFound,
            TryPutAsync(w.Huda, iep, $"objectives/{Guid.CreateVersion7()}/responsible", new { userId = w.MohamedId }));

        foreach (string status in new[] { "Completed", "Cancelled" })
        {
            await SetStatusAsync(Id(iep), status);
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryEditObjectiveAsync(w.Mohamed, iep, looks, v => v["priority"] = 5));
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryGiveToAsync(w.Huda, iep, looks, w.MohamedId));
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryCorrectBaselineAsync(w.Huda, iep, looks, 5, "2026-01-10"));
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryStopAsync(w.Huda, iep, looks));
            Assert.False(Is(ObjectiveNamed(await OnlyIepAsync(w.Huda, w.Student), "LOOKS"), "canEdit"));
        }
    }

    /// <summary>The Draft of Salem with one objective, LOOKS for EYE, which Mohamed is responsible for.</summary>
    private async Task<(JsonElement Iep, JsonElement Looks)> WithLooksAsync(SectionWorld w)
    {
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        JsonElement iep = await DraftAsync(w);
        return (iep, ObjectiveNamed(iep, "LOOKS"));
    }

    private static Task<HttpResponseMessage> TryGiveToOverAsync(SectionWorld w, JsonElement iep, JsonElement objective) =>
        TryPutAsync(w.Huda, iep, $"objectives/{Id(objective)}/responsible", new { userId = w.MohamedId }, Version(iep) + 1);

    private static async Task AssertReadOnlyAsync(SectionWorld w, JsonElement iep, JsonElement objective)
    {
        await AssertRefusedAsync(HttpStatusCode.Conflict, ReadOnly, TryEditObjectiveAsync(w.Mohamed, iep, objective, v => v["priority"] = 5));
        await AssertRefusedAsync(HttpStatusCode.Conflict, ReadOnly, TryGiveToAsync(w.Huda, iep, objective, w.MohamedId));
        await AssertRefusedAsync(HttpStatusCode.Conflict, ReadOnly, TryCorrectBaselineAsync(w.Huda, iep, objective, 5, "2026-01-10"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, ReadOnly, TryStopAsync(w.Huda, iep, objective));
    }
}
