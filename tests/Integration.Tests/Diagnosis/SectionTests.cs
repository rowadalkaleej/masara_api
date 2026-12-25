using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 72: a Supervisor picks the diagnosis sections of an educational diagnosis and gives each to
/// someone, and what a new section starts with.</summary>
public sealed class SectionTests(ApiFactory factory) : SectionTestBase(factory)
{
    [Fact]
    public async Task ASupervisor_PicksASectionPerDiscipline_AndGivesItToAStaffMember_WhoJoinsTheCareTeam()
    {
        using SectionWorld w = await SectionWorldAsync();
        uint version = Version(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)));

        HttpResponseMessage answer = await TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId, version);

        JsonElement diagnosis = await ReadAsync(Task.FromResult(answer), HttpStatusCode.Created);
        Assert.NotEqual(version, Version(diagnosis));
        Assert.Equal($"\"{Version(diagnosis)}\"", answer.Headers.ETag!.Tag);
        Assert.Equal("InProgress", Text(diagnosis, "state"));
        JsonElement summary = Assert.Single(SectionsOf(diagnosis));
        Assert.Equal((w.Entries.Speech, "SPEECH", "مدخل SPEECH", "Entry SPEECH"), Name(summary.GetProperty("discipline")));
        Assert.Equal(("Open", w.MohamedId), (Text(summary, "state"), Id(summary.GetProperty("assignee"))));
        Assert.Equal((0, 3), (summary.GetProperty("answered").GetInt32(), summary.GetProperty("itemCount").GetInt32()));
        Assert.Equal((false, false, true), (Is(summary, "needsReassign"), Is(summary, "isFromOutsideReport"), Is(summary, "canFill")));
        Assert.Equal([w.MohamedId], await MembersAsync(w.Huda, w.Student));

        JsonElement section = await GetAsync(w.Mohamed, SectionUrl(Id(summary)));
        Assert.Equal((w.Diagnosis, "InProgress", w.Student),
            (section.GetProperty("educationalDiagnosisId").GetGuid(), Text(section, "diagnosisState"), Id(section.GetProperty("student"))));
        AssertNow(section, "assignedAt");
        Assert.True(Is(section, "canFill"));

        // Once per discipline, and the order of picking stays.
        await AssertRefusedAsync(HttpStatusCode.Conflict, "diagnosis.sections.already_picked", TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, null));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, null, version));
        await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, w.MohamedId);
        Assert.Equal(["SPEECH", "PSYCH"],
            SectionsOf(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).Select(s => Text(s.GetProperty("discipline"), "code")));
        Assert.Equal([w.MohamedId], await MembersAsync(w.Huda, w.Student));
    }

    [Fact]
    public async Task OnlyAnOfferedDiscipline_CanBePicked_AndTheLinkedOnesAreSuggested()
    {
        using SectionWorld w = await SectionWorldAsync();
        string options = $"{DiagnosisUrl(w.Diagnosis)}/section-options";

        Assert.Equal([("SPEECH", true), ("PSYCH", false)], (await ListAsync(w.Huda, options)).Select(Option));
        foreach (Guid other in new[] { w.Entries.Vision, w.Entries.Eye, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.discipline_not_offered", TryPickAsync(w.Huda, w.Diagnosis, other, null));
        }

        await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        Assert.Equal([("PSYCH", false)], (await ListAsync(w.Huda, options)).Select(Option));

        // A discipline that is no longer in use is not offered.
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/disciplines/{w.Entries.Psychology}/deactivate", null, HttpStatusCode.OK);
        Assert.Empty(await ListAsync(w.Huda, options));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.discipline_not_offered",
            TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, null));
    }

    [Fact]
    public async Task OnlyTheCurrentMedicalDiagnoses_CountForTheOffer_AlsoWithoutTheirReport()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement record = Assert.Single(Records(await PageAsync(w.Huda, w.Student)));
        Assert.Equal("Missing", Text(record, "report"));

        await MarkAsync(w.Huda, record);

        Assert.Equal([("PSYCH", false)], (await ListAsync(w.Huda, $"{DiagnosisUrl(w.Diagnosis)}/section-options")).Select(Option));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.discipline_not_offered",
            TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, null));
    }

    [Fact]
    public async Task ANewSection_HoldsTheStandardItemsAndTheLinkedOnesOfItsDiscipline_EachOnce()
    {
        using SectionWorld w = await SectionWorldAsync();

        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);

        Assert.Equal(new[] { w.Entries.Eye, w.Entries.Words, w.Entries.Name }.Order(), ItemsOf(section).Select(i => i.GetProperty("skillItemId").GetGuid()).Order());
        JsonElement eye = ItemOf(section, w.Entries.Eye);
        Assert.Equal(("مدخل EYE", "Entry EYE", "Rating"), (Text(eye, "nameAr"), Text(eye, "nameEn"), Text(eye, "type")));
        Assert.Equal((w.Entries.SkillArea, "TALK", "مدخل TALK", "Entry TALK"), Name(eye.GetProperty("skillArea")));
        Assert.All(["unit", "target", "direction", "rating", "value", "note"], p => Assert.True(IsNull(eye, p), p));
        JsonElement words = ItemOf(section, w.Entries.Words);
        Assert.Equal(("Quantity", 20m, "HigherIsBetter"), (Text(words, "type"), words.GetProperty("target").GetDecimal(), Text(words, "direction")));
        Assert.Equal(("كلمة", "words"), (Text(words.GetProperty("unit"), "ar"), Text(words.GetProperty("unit"), "en")));
        Assert.Equal("YesNo", Text(ItemOf(section, w.Entries.Name), "type"));
        Assert.Equal((24, 60), (
            await Factory.ScalarAsync<int>("select \"AgeFromMonths\" from diagnosis.section_items where \"SkillItemId\" = @id", ("id", w.Entries.Eye)),
            await Factory.ScalarAsync<int>("select \"AgeToMonths\" from diagnosis.section_items where \"SkillItemId\" = @id", ("id", w.Entries.Eye))));

        // The meanings of the scale show with the items.
        Assert.Equal([(0, 0), (1, 3), (4, 6), (7, 9), (10, 10)],
            section.GetProperty("ratingMeanings").EnumerateArray().Select(m => (m.GetProperty("from").GetInt32(), m.GetProperty("to").GetInt32())));
        Assert.All(section.GetProperty("ratingMeanings").EnumerateArray(), m => Assert.False(string.IsNullOrEmpty(Text(m, "nameAr"))));
    }

    [Fact]
    public async Task ALaterCatalogChange_ChangesNothingOnTheSection()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement before = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Task RenameAsync(string list, Guid id, string code, object? attributes = null, Guid? parentId = null) =>
            SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/{list}/{id}", new { code, nameAr = "اسم جديد", nameEn = "New name", parentId, attributes }, HttpStatusCode.OK);

        Guid domain = (await GetAsync(w.Layla, $"{Catalog}/skill-areas/{w.Entries.SkillArea}")).GetProperty("parentId").GetGuid();
        await RenameAsync("disciplines", w.Entries.Speech, "SPEECH");
        await RenameAsync("skill-areas", w.Entries.SkillArea, "TALK", parentId: domain);
        await RenameAsync("skill-items", w.Entries.Words, "WORDS",
            new { type = "Quantity", discipline = w.Entries.Speech, unit = new { ar = "جملة", en = "sentences" }, target = 5, direction = "LowerIsBetter" }, w.Entries.SkillArea);
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/skill-items/{w.Entries.Eye}/deactivate", null, HttpStatusCode.OK);
        await SendAsync(w.Layla, HttpMethod.Delete, $"{Catalog}/medical-diagnoses/{w.World.Catalog.Autism}/links/{w.Entries.Name}", null, HttpStatusCode.OK);

        JsonElement after = await GetAsync(w.Mohamed, SectionUrl(Id(before)));
        Assert.Equal(before.GetProperty("discipline").GetRawText(), after.GetProperty("discipline").GetRawText());
        Assert.Equal(before.GetProperty("items").GetRawText(), after.GetProperty("items").GetRawText());

        // What is no longer offered is still filled.
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(before), [Answer(Id(ItemOf(before, w.Entries.Eye)), rating: 4)]));
    }

    [Fact]
    public async Task TheAssignees_AreTheStaffOfTheBranch_TheMatchingFirst_WithWhoIsOnTheCareTeam()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid specialization = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/specializations", new { code = "SLP", nameAr = "نطق", nameEn = "Speech" }, HttpStatusCode.Created));
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-diagnoses/{w.World.Catalog.Autism}/links/{specialization}", null, HttpStatusCode.OK);
        Guid zaid = await CreateUserAsync(w.Ahmed, "zaid", Teacher, Riyadh);
        await CreateUserAsync(w.Ahmed, "basma", Teacher, Riyadh);
        await CreateUserAsync(w.Ahmed, "jeddahs", Teacher, Jeddah);
        await SendAsync(w.Ahmed, HttpMethod.Put, $"/api/v1/education/branches/{Riyadh}/teachers/{zaid}/specialization",
            new { specializationIds = new[] { specialization } }, HttpStatusCode.OK);
        await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        string url = $"{DiagnosisUrl(w.Diagnosis)}/assignees";

        JsonElement[] all = await ListAsync(w.Huda, url);

        Assert.Equal([("zaid", true, false), ("Mohamed Al-Otaibi", false, true), ("basma", false, false)],
            all.Select(a => (Text(a.GetProperty("user"), "fullName"), Is(a, "matches"), Is(a, "isMember"))));
        Assert.Equal("SLP", Text(Assert.Single(all[0].GetProperty("specializations").EnumerateArray()), "code"));
        Assert.Equal("zaid", Text(Assert.Single(await ListAsync(w.Huda, $"{url}?search=ZAI")).GetProperty("user"), "fullName"));
    }

    [Fact]
    public async Task ASection_IsGivenOnlyToAnActiveTeacherOrSpecialistOfTheBranch_OrKeptForTheSupervisors()
    {
        using SectionWorld w = await SectionWorldAsync();
        const string notStaff = "diagnosis.sections.assignee_not_staff_of_branch";
        Guid inJeddah = await CreateUserAsync(w.Ahmed, "jeddahs", Teacher, Jeddah);
        Guid gone = await CreateUserAsync(w.Ahmed, "gone", Teacher, Riyadh);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/identity/users/{gone}/deactivate", null, HttpStatusCode.NoContent);
        Guid[] others = [inJeddah, gone, Guid.CreateVersion7(), await Factory.UserIdAsync("huda@masara.test")];
        foreach (Guid other in others)
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, notStaff, TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, other));
        }

        // Nothing of a refused pick stays.
        Assert.Empty(SectionsOf(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        Assert.True(IsNull(section, "assignee") && IsNull(section, "assignedAt"));
        Assert.False(Is(section, "needsReassign"));
        Assert.Empty(await MembersAsync(w.Huda, w.Student));

        foreach (Guid other in others)
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, notStaff, TryAssignAsync(w.Huda, Id(section), other));
        }

        HttpResponseMessage given = await TryAssignAsync(w.Huda, Id(section), w.MohamedId, Version(section));
        JsonElement his = await ReadAsync(Task.FromResult(given));
        Assert.Equal(w.MohamedId, Id(his.GetProperty("assignee")));
        Assert.Equal($"\"{Version(his)}\"", given.Headers.ETag!.Tag);
        Assert.Equal([w.MohamedId], await MembersAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryAssignAsync(w.Huda, Id(section), null, Version(section)));

        // Taking it back takes nobody off the team.
        Assert.True(IsNull(await ReadAsync(TryAssignAsync(w.Huda, Id(section), null)), "assignee"));
        Assert.Equal([w.MohamedId], await MembersAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYours, TrySaveAsync(w.Mohamed, Id(section)));
    }

    [Fact]
    public async Task AnEntryDeletedAtTheSameMoment_IsNotPutOnTheSection()
    {
        using SectionWorld w = await SectionWorldAsync();

        HttpResponseMessage refused = await Factory.SendWhileAnotherCommitsAsync(
            "delete from catalog.standard_set_entries where \"DefinitionId\" = @entry; delete from catalog.definitions where \"Id\" = @entry",
            [("entry", w.Entries.Psychology)], () => TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, null));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.discipline_not_offered", Task.FromResult(refused));
    }

    [Fact]
    public async Task WhatASectionUses_CannotBeDeletedFromTheCatalog_AndTheUsageNamesTheSections()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        await ReadAsync(TrySaveAsync(w.Huda, Id(section), tools: [Tool(w.Entries.Articulation, "2026-10-01", ("Total", "12"))]));

        foreach ((string list, Guid entry) in new[]
        {
            ("disciplines", w.Entries.Speech), ("skill-items", w.Entries.Eye), ("skill-areas", w.Entries.SkillArea), ("tools", w.Entries.Articulation),
        })
        {
            JsonElement refused = await SendAsync(w.Layla, HttpMethod.Delete, $"{Catalog}/{list}/{entry}", null, HttpStatusCode.Conflict);
            JsonElement usage = Assert.Single(refused.GetProperty("usage").EnumerateArray(), u => Text(u, "kind") == "diagnosis.sections");
            Assert.Equal(1, usage.GetProperty("count").GetInt32());
        }
    }

    private static (string? Code, bool IsSuggested) Option(JsonElement option) => (Text(option.GetProperty("discipline"), "code"), Is(option, "isSuggested"));

    private static (Guid Id, string? Code, string? NameAr, string? NameEn) Name(JsonElement name) =>
        (Id(name), Text(name, "code"), Text(name, "nameAr"), Text(name, "nameEn"));
}
