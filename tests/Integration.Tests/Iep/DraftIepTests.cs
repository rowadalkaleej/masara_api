using System.Net;
using System.Text.Json;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using global::Diagnosis.Contracts;
using Integration.Tests.Diagnosis;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 78: an approved Eligible diagnosis gives the student one Draft IEP, already filled in.</summary>
public sealed class DraftIepTests(ApiFactory factory) : IepTestBase(factory)
{
    [Fact]
    public async Task AnEligibleApproval_MakesADraft_WithOneGoalForTheDomain_AndTheOnlyLinkedObjective()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid goal = await GoalAsync(w);
        Guid strategy = await EntryAsync(w, "teaching-strategies", "MODEL");
        Guid calls = await ObjectiveAsync(w, "CALLS", goal, [w.Entries.Name], a =>
        {
            a["measurementType"] = "PercentCorrect";
            a["target"] = 80;
            a["masteryRule"] = new System.Text.Json.Nodes.JsonObject { ["sessions"] = 5, ["consecutive"] = false };
            a["suggestedStrategy"] = strategy;
            a["suggestedFamilyActivity"] = new System.Text.Json.Nodes.JsonObject { ["ar"] = "نادوه باسمه", ["en"] = "Call his name" };
        });
        await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        await ObjectiveAsync(w, "WATCHES", goal, [w.Entries.Eye]);
        Assert.Empty(await ListIepsAsync(w.Huda, w.Student));

        JsonElement iep = await DraftAsync(w);

        Assert.Equal(("Draft", w.Student, w.Diagnosis, InDays(14)),
            (Text(iep, "status"), Id(iep.GetProperty("student")), iep.GetProperty("educationalDiagnosisId").GetGuid(), Text(iep, "activateBy")));
        Assert.True(IsNull(iep, "setUpAt"));
        Assert.True(IsNull(iep, "familyPriorities") && IsNull(iep, "studentViews"));
        Assert.Empty(Services(iep, "academicServices"));
        JsonElement service = Assert.Single(Services(iep));
        Assert.Equal("COM", Text(service.GetProperty("domain"), "code"));
        Assert.True(IsNull(service, "subject"));

        // Several for EYE and none for WORDS: a person decides.
        Assert.Equal(["Entry EYE", "Entry WORDS"], Points(service, "pointsWithoutObjective"));
        JsonElement objective = Assert.Single(service.GetProperty("objectives").EnumerateArray());
        Assert.Equal(calls, objective.GetProperty("catalogObjectiveId").GetGuid());
        Assert.Equal(["Entry NAME"], Points(objective));
        Assert.Equal(("مدخل CALLS", "Entry CALLS"), Both(objective.GetProperty("performance")));
        Assert.Equal(("في الفصل", "In class"), Both(objective.GetProperty("condition")));
        Assert.Equal(("8 من 10", "8 of 10"), Both(objective.GetProperty("criterion")));
        Assert.Equal(("PercentCorrect", 0m, InDays(0), 80m, 1), (Text(objective, "measurementType"), objective.GetProperty("baseline").GetDecimal(),
            Text(objective, "baselineOn"), objective.GetProperty("target").GetDecimal(), objective.GetProperty("priority").GetInt32()));
        Assert.Equal((5, false), MasteryOf(objective));
        Assert.Equal(w.MohamedId, Id(objective.GetProperty("responsible")));
        Assert.Equal("Entry MODEL", Text(objective.GetProperty("suggestedStrategy"), "nameEn"));
        Assert.Equal(("نادوه باسمه", "Call his name"), Both(objective.GetProperty("suggestedFamilyActivity")));

        // Who filled the section is the care team.
        JsonElement member = Assert.Single(iep.GetProperty("careTeam").EnumerateArray());
        Assert.Equal((w.MohamedId, true, false, 1), (Id(member.GetProperty("user")), Is(member, "hasAccess"), Is(member, "isOutsideSpecialization"),
            member.GetProperty("responsibleFor").GetInt32()));

        JsonElement level = Assert.Single(iep.GetProperty("presentLevel").EnumerateArray());
        Assert.Equal("COM", Text(level.GetProperty("domain"), "code"));
        Assert.Equal(("يحب الموسيقى.", "يحب الموسيقى."), Both(level.GetProperty("strengths")));
        string[] needs = Text(level.GetProperty("needs"), "en")!.Split('\n');
        Assert.Equal("جلسات نطق.", needs[0]);
        Assert.Equal(["Entry EYE", "Entry NAME", "Entry WORDS"], needs[1..].Order(StringComparer.Ordinal));
        Assert.DoesNotContain("SECRET", iep.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARatingAndAQuantity_TakeTheirBaselineAndTargetFromTheItem_AndTheRuleOfTheTemplate()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        await ObjectiveAsync(w, "SAYS", goal, [w.Entries.Words], a => a["measurementType"] = "Quantity");

        JsonElement iep = await DraftAsync(w);

        Assert.Equal(["Entry NAME"], Uncovered(iep));
        JsonElement[] objectives = ObjectivesOf(iep);
        Assert.Equal([("Rating", 6m, 10m, 2), ("Quantity", 19m, 20m, 3)], objectives.Select(o =>
            (Text(o, "measurementType"), o.GetProperty("baseline").GetDecimal(), o.GetProperty("target").GetDecimal(), o.GetProperty("priority").GetInt32())));
        Assert.All(objectives, o => Assert.Equal((3, true), MasteryOf(o)));
        Assert.True(IsNull(objectives[0], "unit"));
        Assert.Equal(("كلمة", "words"), Both(objectives[1].GetProperty("unit")));
        Assert.Equal("HigherIsBetter", Text(objectives[1], "direction"));
    }

    [Fact]
    public async Task YesOrNoItemsOfAChecklist_ShareTheirOneObjective_WithTheShareAnsweredYes_AndTheRuleOfTheChecklist()
    {
        using SectionWorld w = await SectionWorldAsync();
        await EditStandardTemplateAsync(w, sessions: 6, consecutive: false);
        Guid checklist = await CreateChecklistAsync(w, "LIST", w.Entries.Speech,
            Item("Waves", "Greets", w.Entries.SkillArea), Item("Nods", "Greets", w.Entries.SkillArea), Item("Smiles", "Greets", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        section = await ReadAsync(TryAddChecklistAsync(w.Huda, section, checklist));
        JsonElement[] items = [ItemNamed(section, "Waves"), ItemNamed(section, "Nods"), ItemNamed(section, "Smiles")];
        await ObjectiveAsync(w, "GREETS", await GoalAsync(w), [.. items.Select(i => i.GetProperty("skillItemId").GetGuid())], a =>
        {
            a["measurementType"] = "PercentCorrect";
            a["target"] = 90;
        });
        await ReadAsync(TrySaveAsync(w.Huda, Id(section), [YesNo(Id(items[0]), "Yes"), YesNo(Id(items[1]), "No"), YesNo(Id(items[2]), "No")]));

        // Waves is a strength, which needs no priority.
        object[] decisions = [Propose(Id(items[0]), "AddToIep"), Propose(Id(items[1]), "AddToIep", 4), Propose(Id(items[2]), "AddToIep", 2)];
        await ReadAsync(TrySignWithAsync(w.Huda, Id(section), decisions));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, decisions)));
        await DrainOutboxAsync();

        JsonElement iep = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Empty(Uncovered(iep));
        JsonElement objective = Assert.Single(ObjectivesOf(iep));
        Assert.Equal(["Smiles", "Nods", "Waves"], Points(objective));
        Assert.Equal([false, false, true], objective.GetProperty("points").EnumerateArray().Select(p => Is(p, "isStrength")));
        Assert.Equal((33.33m, 90m, 2), (objective.GetProperty("baseline").GetDecimal(), objective.GetProperty("target").GetDecimal(), objective.GetProperty("priority").GetInt32()));
        Assert.Equal((3, true), MasteryOf(objective));
        Assert.Equal((6, false), MasteryOf(iep.GetProperty("settings")));

        // Huda signed the section and is not on the care team, so nobody is responsible yet.
        Assert.True(IsNull(objective, "responsible"));
        Assert.Empty(iep.GetProperty("careTeam").EnumerateArray());
    }

    [Fact]
    public async Task AcademicPoints_GoBySubject_FromTheirObjectives_ElseFromTheSkillArea_ElseWithoutOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid arabic = await SubjectAsync(w, "ARB");
        Guid maths = await SubjectAsync(w, "MTH");
        Guid academic = await EntryAsync(w, "domains", "ACD");
        Guid reading = await EntryAsync(w, "skill-areas", "READING", academic);
        Guid counting = await EntryAsync(w, "skill-areas", "COUNTING", academic);
        Guid reads = await StandardItemAsync(w, "READS", reading);
        Guid counts = await StandardItemAsync(w, "COUNTS", counting);
        Guid copies = await StandardItemAsync(w, "COPIES", reading);
        Guid spells = await StandardItemAsync(w, "SPELLS", reading);
        Guid arabicGoal = await EntryAsync(w, "goals", "ARABIC", academic, new { subject = arabic });
        Guid mathsGoal = await EntryAsync(w, "goals", "MATHS", academic, new { subject = maths, skillArea = counting });
        await ObjectiveAsync(w, "READ", arabicGoal, [reads]);

        // Two objectives of one subject, and two of two subjects.
        await ObjectiveAsync(w, "COPY-A", arabicGoal, [copies]);
        await ObjectiveAsync(w, "COPY-B", arabicGoal, [copies]);
        await ObjectiveAsync(w, "SPELL-A", arabicGoal, [spells]);
        await ObjectiveAsync(w, "SPELL-B", mathsGoal, [spells]);

        JsonElement iep = await DraftWithRatingsAsync(w, (reads, 2), (counts, 3), (copies, 4), (spells, 5), (w.Entries.Eye, 6));

        Assert.Equal("COM", Text(Assert.Single(Services(iep)).GetProperty("domain"), "code"));
        JsonElement[] services = Services(iep, "academicServices");
        Assert.Equal(["ARB", "MTH", null], services.Select(s => IsNull(s, "subject") ? null : Text(s.GetProperty("subject"), "code")));
        Assert.Equal(["Entry READS"], Points(Assert.Single(services[0].GetProperty("objectives").EnumerateArray())));
        Assert.Equal([["Entry COPIES"], ["Entry COUNTS"], ["Entry SPELLS"]], services.Select(s => Points(s, "pointsWithoutObjective")));
        Assert.Equal(["ACD", "COM"], iep.GetProperty("presentLevel").EnumerateArray().Select(l => Text(l.GetProperty("domain"), "code")));
    }

    [Theory]
    [InlineData("NotEligible")]
    [InlineData("UnderObservation")]
    public async Task AnotherOutcome_MakesNoIep_AndNoRouteMakesOneByHand(string outcome)
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental, outcome);
        await DrainOutboxAsync();

        Assert.Empty(await ListIepsAsync(w.Huda, w.Student));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await SendVersionedAsync(w.Huda, HttpMethod.Post, IepsOf(w.Student), new { }, null)).StatusCode);
    }

    [Fact]
    public async Task AMissingMedicalReport_DoesNotStopTheDraft_AndADiagnosisWithoutPointsGivesAnEmptyOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));

        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        await DrainOutboxAsync();

        JsonElement iep = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal("Draft", Text(iep, "status"));
        Assert.Empty(Services(iep));
        Assert.Empty(iep.GetProperty("presentLevel").EnumerateArray());
    }

    [Fact]
    public async Task AReDiagnosis_LeavesTheDraftAsItIs_AndMakesOneWhenThereIsNone()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement draft = await DraftAsync(w);

        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Sensory);
        await DrainOutboxAsync();
        Assert.Equal(draft.GetRawText(), (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());

        await SetStatusAsync(Id(draft), "Active");
        Guid next = await StartAsync(w.Huda, w.Student);
        await ApproveAgainAsync(w.Huda, next, w.World.Catalog.Developmental);
        await DrainOutboxAsync();

        JsonElement[] ieps = await ListIepsAsync(w.Huda, w.Student);
        Assert.Equal(["Draft", "Active"], ieps.Select(i => Text(i, "status")));
        Assert.Equal(next, (await GetAsync(w.Huda, IepUrl(Id(ieps[0])))).GetProperty("educationalDiagnosisId").GetGuid());
    }

    [Fact]
    public async Task AnApprovalDeliveredTwice_MakesOneDraft_AndNoneAfterItIsActive()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveForIepAsync(w);

        await DeliverInTurnAsync(w.Student, w.Diagnosis, w.Diagnosis);
        JsonElement draft = await OnlyIepAsync(w.Huda, w.Student);

        // The one from the approval itself comes last.
        await DrainOutboxAsync();
        await SetStatusAsync(Id(draft), "Active");
        await DeliverInTurnAsync(w.Student, w.Diagnosis);
        Assert.Equal(Id(draft), Id(await OnlyIepAsync(w.Huda, w.Student)));
        Assert.Equal(1, (await GetAsync(w.Huda, $"{IepUrl(Id(draft))}/history")).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task TwoDiagnosesDeliveredAtOnce_MakeOneDraft()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveForIepAsync(w);
        Guid second = await StartAsync(w.Huda, w.Student);
        await ApproveAgainAsync(w.Huda, second, w.World.Catalog.Developmental);

        await DeliverInTurnAsync(w.Student, second, w.Diagnosis);

        Assert.Equal(second, (await OnlyIepAsync(w.Huda, w.Student)).GetProperty("educationalDiagnosisId").GetGuid());
    }

    [Fact]
    public async Task TheSupervisorsOfTheBranch_AreToldOfTheDraft_ButNotTheOneWhoApproved()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);

        JsonElement draft = await DraftAsync(w);

        JsonElement told = Assert.Single(await ToldAsync(reem, DraftCreatedKey));
        Assert.Equal(IepLink(draft), Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        foreach (HttpClient other in new[] { w.Huda, w.Omar, w.Layla, w.Mohamed, w.Ahmed })
        {
            Assert.Empty(await ToldAsync(other, DraftCreatedKey));
        }
    }

    [Fact]
    public async Task TheHistory_StartsWithTheDraft_UnderTheOneWhoApproved()
    {
        using SectionWorld w = await SectionWorldAsync();
        await AgeRangeAsync(w, "ALL", 0, 1200);
        JsonElement draft = await DraftAsync(w);

        JsonElement entry = Assert.Single(await ItemsAsync(w.Mohamed, $"{IepUrl(Id(draft))}/history"));

        Assert.Equal(("Created", "huda"), (Text(entry, "kind"), Text(entry.GetProperty("by"), "fullName")));
        AssertNow(entry, "at");
        JsonElement[] changes = [.. entry.GetProperty("changes").EnumerateArray()];
        Assert.Equal(["template", "ageRange"], changes.Select(c => Text(c, "field")));
        Assert.All(changes, c => Assert.True(IsNull(c, "before")));
        Assert.Equal(("مدخل ALL", "Entry ALL"), Both(changes[1].GetProperty("after")));
    }

    private static string IepLink(JsonElement iep) => $"/iep/ieps/{Id(iep)}";

    /// <summary>No route changes the status yet.</summary>
    private Task SetStatusAsync(Guid iep, string status) =>
        Factory.ExecuteAsync("update iep.ieps set \"Status\" = @status where \"Id\" = @id", ("status", status), ("id", iep));

    /// <summary>Delivers the approvals of these diagnoses to the module, each as an event of its own, while somebody else holds the
    /// IEPs of the student: they wait for each other and get them in this order.</summary>
    private async Task DeliverInTurnAsync(Guid student, params Guid[] diagnoses)
    {
        Guid huda = await HudaIdAsync();
        await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", student))],
            [.. diagnoses.Select(d => (Func<Task<HttpResponseMessage>>)(() => DeliverAsync(d)))]);

        async Task<HttpResponseMessage> DeliverAsync(Guid diagnosis)
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            IIntegrationEventHandler<EducationalDiagnosisApproved> handler = scope.ServiceProvider
                .GetServices<IIntegrationEventHandler<EducationalDiagnosisApproved>>().Single(h => h.GetType().GenericTypeArguments[0].Name == "IepDbContext");
            await handler.HandleAsync(new EducationalDiagnosisApproved(
                Guid.CreateVersion7(), Factory.Clock.GetUtcNow(), diagnosis, student, "FirstDiagnosis", "Eligible", huda), CancellationToken.None);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private static async Task EditStandardTemplateAsync(SectionWorld w, int sessions, bool consecutive)
    {
        JsonElement standard = (await ItemsAsync(w.Layla, $"{Catalog}/iep-templates")).Single(t => Text(t, "code") == "STANDARD");
        await EditEntryAsync(w, $"{Catalog}/iep-templates/{Id(standard)}",
            a => a["masteryRule"] = new System.Text.Json.Nodes.JsonObject { ["sessions"] = sessions, ["consecutive"] = consecutive });
    }

    private static async Task<Guid> SubjectAsync(SectionWorld w, string code) => Id(await SendAsync(
        w.Ahmed, HttpMethod.Post, "/api/v1/education/subjects", new { code, nameAr = $"مادة {code}", nameEn = $"Subject {code}" }, HttpStatusCode.Created));

    /// <summary>A rating of Speech that every student is offered.</summary>
    private static async Task<Guid> StandardItemAsync(SectionWorld w, string code, Guid skillArea)
    {
        Guid item = await EntryAsync(w, "skill-items", code, skillArea, new { type = "Rating", discipline = w.Entries.Speech });
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{item}", null, HttpStatusCode.NoContent);
        return item;
    }
}
