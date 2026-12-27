using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the family role of an IEP, and what the catalog fills in.</summary>
public sealed class FamilyRoleTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string AlreadyAdded = "iep.family_role.already_added";
    private const string NoPractice = "iep.family_role.not_found";

    [Fact]
    public async Task TheFamilyRole_ListsObjectivesOfTheIep_AndHowTheSchoolContactsTheFamily()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await DraftAsync(w);
        Guid says = Id(ObjectiveNamed(iep, "SAYS"));

        JsonElement read = await ReadAsync(TryPutAsync(
            w.Huda, iep, "family-role", new { contactHow = " مكالمة ", contactHowOften = "كل أسبوعين", guidance = "القراءة قبل النوم" }, Version(iep)));
        JsonElement family = SectionOf(read, "familyRole");
        Assert.Equal(("مكالمة", "كل أسبوعين", "القراءة قبل النوم"), (Text(family, "contactHow"), Text(family, "contactHowOften"), Text(family, "guidance")));

        read = await ReadAsync(TryPostAsync(w.Huda, iep, "family-role/practices", Practice(says, "Name things at dinner")));
        Assert.Contains(("Entry SAYS", "Name things at dinner", false), PracticedIn(read));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, TryPostAsync(w.Huda, iep, "family-role/practices", Practice(says, "Again")));

        string url = $"family-role/practices/{Id(Practices(read).Single(p => Id(p.GetProperty("objective")) == says))}";
        await ReadAsync(TryPutAsync(w.Layla, iep, url, new { instruction = new { ar = "سموا الأشياء", en = "Name things" } }));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("FamilyPracticeChanged", Text(line, "kind"));
        Assert.Equal([("instruction", "Name things at dinner", "Name things")], ChangesOf(line));
        Assert.Equal("Entry SAYS", Text(line.GetProperty("changes")[0].GetProperty("of"), "en"));

        read = await ReadAsync(TryDeleteAsync(w.Huda, iep, url));
        Assert.DoesNotContain(PracticedIn(read), p => p.Objective == "Entry SAYS");
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoPractice, TryDeleteAsync(w.Huda, iep, url));

        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "family-role/practices", new { }), "objectiveId", "instruction");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "family-role/practices", Practice(says, " ")), "instruction");
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "family-role", new { contactHow = new string('a', 201) }), "contactHow");
    }

    [Fact]
    public async Task TheSuggestedFamilyActivity_IsFilledInWhenTheSectionComes_AndLeavesWithItWhileNobodyWroteInIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await DraftAsync(w);
        Assert.Empty(Practices(iep));

        JsonElement read = await ReadAsync(TryAddSectionAsync(w.Huda, iep, "FamilyRole"));

        Assert.Equal([("Entry LOOKS", "Look at him", true)], PracticedIn(read));
        Assert.True(HasEntry(read, "familyRole"));
        Assert.Equal([("section", null, "FamilyRole"), ("instruction", null, "Look at him")], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));

        // Nobody wrote it, so the section can still be hidden, and it comes back with it.
        read = await ReadAsync(TryDeleteAsync(w.Huda, iep, "sections/FamilyRole"));
        Assert.False(IsShown(read, "familyRole") || HasEntry(read, "familyRole"));
        Assert.Empty(Practices(read));
        read = await ReadAsync(TryPostAsync(w.Huda, iep, "family-role/practices", Practice(Id(ObjectiveNamed(iep, "SAYS")), "Name things")));
        Assert.Equal([("Entry LOOKS", "Look at him", true), ("Entry SAYS", "Name things", false)], PracticedIn(read).OrderBy(p => p.Objective, StringComparer.Ordinal));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sections.not_empty", TryDeleteAsync(w.Huda, iep, "sections/FamilyRole"));
    }

    [Fact]
    public async Task WhatSomebodyRewroteOrTookOut_IsNotFilledInAgain()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid goal = await GoalAsync(w);
        foreach ((string code, Guid item) in new[] { ("LOOKS", w.Entries.Eye), ("CALLS", w.Entries.Name) })
        {
            await ObjectiveAsync(w, code, goal, [item], a => a["suggestedFamilyActivity"] = new JsonObject { ["ar"] = $"نشاط {code}", ["en"] = $"Do {code}" });
        }

        // Two for WORDS, so the Draft leaves the choice to a person.
        Guid later = await ObjectiveAsync(w, "LATER", goal, [w.Entries.Words], a =>
            a["suggestedFamilyActivity"] = new JsonObject { ["ar"] = "نشاط LATER", ["en"] = "Do LATER" });
        await ObjectiveAsync(w, "OTHER", goal, [w.Entries.Words]);
        Guid kids = await TemplateAsync(w, "KIDS");
        JsonElement iep = await DraftAsync(w);
        Guid standard = Id(iep.GetProperty("template"));

        // KIDS requires the family role.
        JsonElement read = await ReadAsync(TryPutAsync(w.Huda, iep, "template", new { templateId = kids }));
        Assert.Equal([("Entry CALLS", "Do CALLS", true), ("Entry LOOKS", "Do LOOKS", true)], Sorted(read));
        await ReadAsync(TryPutAsync(w.Huda, iep, $"family-role/practices/{PracticeOf(read, "CALLS")}", new { instruction = new { en = "Call his name" } }));
        await ReadAsync(TryDeleteAsync(w.Huda, iep, $"family-role/practices/{PracticeOf(read, "LOOKS")}"));

        // An objective that is picked while the section is on the IEP brings its activity.
        read = await ReadAsync(TryAddObjectiveAsync(w.Mohamed, iep, later, ["Entry WORDS"]));
        Assert.Equal([("Entry CALLS", "Call his name", false), ("Entry LATER", "Do LATER", true)], Sorted(read));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("ObjectiveAdded", Text(line, "kind"));
        Assert.Contains(("instruction", null, "Do LATER"), ChangesOf(line));

        // The standard template hides the section, but somebody wrote in it. Back on KIDS nothing is filled in twice.
        read = await ReadAsync(TryPutAsync(w.Huda, iep, "template", new { templateId = standard }));
        Assert.True(IsShown(read, "familyRole"));
        read = await ReadAsync(TryPutAsync(w.Huda, iep, "template", new { templateId = kids }));
        Assert.Equal([("Entry CALLS", "Call his name", false), ("Entry LATER", "Do LATER", true)], Sorted(read));

        // An objective that is taken off goes from it too.
        read = await ReadAsync(TryRemoveAsync(w.Huda, iep, ObjectiveNamed(iep, "CALLS")));
        Assert.Equal([("Entry LATER", "Do LATER", true)], Sorted(read));
        Assert.Contains(("instruction", "Call his name", null), ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
    }

    [Fact]
    public async Task ADraftOnATemplateThatShowsTheSection_StartsFilledIn()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement template = (await ItemsAsync(w.Layla, $"{Catalog}/iep-templates")).Single(t => Text(t, "code") == "STANDARD");
        await EditEntryAsync(w, $"{Catalog}/iep-templates/{Id(template)}", a => a["familyRole"] = "Shown");

        JsonElement iep = await DraftAsync(w);

        Assert.Equal([("Entry LOOKS", "Look at him", true)], PracticedIn(iep));
    }

    [Fact]
    public async Task APendingOrStoppedObjective_IsNotAdded_AndOneThatIsStoppedLaterStays()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");
        JsonElement read = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.family_role.objective_pending",
            TryPostAsync(w.Huda, iep, "family-role/practices", Practice(Id(Own(read)), "Tell stories")));

        (JsonElement looks, JsonElement says) = (ObjectiveNamed(iep, "LOOKS"), ObjectiveNamed(iep, "SAYS"));
        await ReadAsync(TryAddSectionAsync(w.Huda, iep, "FamilyRole"));
        await ReadAsync(TryStopAsync(w.Huda, iep, looks));
        read = await ReadAsync(TryStopAsync(w.Huda, iep, says));

        Assert.Equal("Stopped", Text(Assert.Single(Practices(read)).GetProperty("objective"), "status"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.read_only",
            TryPostAsync(w.Huda, iep, "family-role/practices", Practice(Id(says), "Name things")));
    }

    [Fact]
    public async Task TheSameObjectiveAddedTwiceAtOnce_StandsOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await DraftAsync(w);
        Guid says = Id(ObjectiveNamed(iep, "SAYS"));

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryPostAsync(w.Huda, iep, "family-role/practices", Practice(says, "One")),
            () => TryPostAsync(w.Layla, iep, "family-role/practices", Practice(says, "Two")));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyAdded, Task.FromResult(answers[1]));
    }

    private static (string? Objective, string? Instruction, bool IsPrefilled)[] Sorted(JsonElement iep) =>
        [.. PracticedIn(iep).OrderBy(p => p.Objective, StringComparer.Ordinal)];

    private static Guid PracticeOf(JsonElement iep, string code) =>
        Id(Practices(iep).Single(p => Text(p.GetProperty("objective").GetProperty("performance"), "en") == $"Entry {code}"));
}
