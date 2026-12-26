using System.Net;
using System.Text.Json;
using Integration.Tests.SpecialEducation;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 73: yes or no items and checklists in a diagnosis section.</summary>
public sealed class ChecklistSectionTests(ApiFactory factory) : SectionTestBase(factory)
{
    private const string DoesNotFit = "diagnosis.sections.answer_does_not_fit";
    private const string NeedsNote = "diagnosis.sections.not_assessed_needs_note";

    [Fact]
    public async Task AYesOrNoItem_TakesYesNoOrNotAssessedWithANote_AndNothingElse()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        Assert.True(IsNull(ItemOf(section, w.Entries.Name), "answer"));

        foreach (string answer in new[] { "Yes", "No" })
        {
            JsonElement saved = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(name, answer)]));
            Assert.Equal(answer, Text(ItemOf(saved, w.Entries.Name), "answer"));
        }

        foreach (string other in new[] { "Maybe", "yes", "1", "" })
        {
            await AssertInvalidAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 5), Answer(words), YesNo(name, other)]), "answers[2].answer");
        }

        foreach (string? note in new[] { null, "", " \t\n " })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, NeedsNote, TrySaveAsync(w.Mohamed, Id(section), [YesNo(name, "NotAssessed", note)]));
        }

        foreach (Guid item in new[] { eye, words })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, DoesNotFit, TrySaveAsync(w.Mohamed, Id(section), [YesNo(item, "Yes")]));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, DoesNotFit, TrySaveAsync(w.Mohamed, Id(section), [YesNo(item, "NotAssessed", "غائب")]));
        }

        // Nothing of what was refused is saved.
        JsonElement read = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal("No", Text(ItemOf(read, w.Entries.Name), "answer"));
        Assert.True(IsNull(ItemOf(read, w.Entries.Eye), "rating"));

        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(name, "NotAssessed", " لم يتعاون اليوم ")]));
        JsonElement notAssessed = ItemOf(await GetAsync(w.Huda, SectionUrl(Id(section))), w.Entries.Name);
        Assert.Equal(("NotAssessed", "لم يتعاون اليوم"), (Text(notAssessed, "answer"), Text(notAssessed, "note")));

        // It counts as answered, and holds up nothing.
        JsonElement summary = Assert.Single(SectionsOf(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))));
        Assert.Equal((1, 3), (summary.GetProperty("answered").GetInt32(), summary.GetProperty("itemCount").GetInt32()));
        Assert.Equal("Signed", Text(await ReadAsync(TrySignAsync(w.Mohamed, Id(section))), "state"));

        JsonElement answered = Assert.Single(await AuditAsync(w.Ahmed, "SectionSkillItem", name),
            e => Text(e, "action") == "Update" && e.GetProperty("newValues").TryGetProperty("Note", out _));
        Assert.Equal("***", Text(answered.GetProperty("newValues"), "YesNo"));
        Assert.DoesNotContain("NotAssessed", answered.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACareTeamMember_AddsAChecklistOfTheDiscipline_WhichBringsItsItemsInItsOrder()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid hearing = await CreateChecklistAsync(w, "HEAR", w.Entries.Speech,
            Item("Points", "First words", w.Entries.SkillArea), Item("Name", "First words", w.Entries.SkillArea) with { Id = w.Entries.Name },
            Item("Waves", "Gestures", w.Entries.SkillArea), Item("Claps", "First words", w.Entries.SkillArea));
        Guid other = await CreateChecklistAsync(w, "FOCUSED", w.Entries.Psychology, Item("Sits", "Sitting", w.Entries.SkillArea));
        Guid inactive = await CreateChecklistAsync(w, "OLD", w.Entries.Speech, Item("Blows", "Breath", w.Entries.SkillArea));
        await SendAsync(w.Layla, HttpMethod.Post, $"{Checklists}/{inactive}/deactivate", null, HttpStatusCode.OK);
        Guid name = Id(ItemOf(section, w.Entries.Name));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(name, "Yes", "سمع اسمه")]));

        JsonElement option = Assert.Single(await ListAsync(w.Mohamed, OptionsOf(section)));
        Assert.Equal((hearing, "قائمة HEAR", "Checklist HEAR", 1, 4), (option.GetProperty("checklistId").GetGuid(), Text(option, "nameAr"), Text(option, "nameEn"),
            option.GetProperty("versionNumber").GetInt32(), option.GetProperty("itemCount").GetInt32()));
        foreach (Guid refused in new[] { other, inactive, w.Entries.Eye, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.checklist_not_offered", TryAddChecklistAsync(w.Mohamed, section, refused));
        }

        await AssertInvalidAsync(TryAddChecklistAsync(w.Mohamed, section, null), "checklistId");

        HttpResponseMessage answer = await TryAddChecklistAsync(w.Mohamed, section, hearing, Version(section));

        JsonElement added = await ReadAsync(Task.FromResult(answer));
        Assert.NotEqual(Version(section), Version(added));
        Assert.Equal($"\"{Version(added)}\"", answer.Headers.ETag!.Tag);
        JsonElement checklist = Assert.Single(added.GetProperty("checklists").EnumerateArray());
        Assert.Equal((hearing, "قائمة HEAR", "Checklist HEAR", 1, w.MohamedId), (checklist.GetProperty("checklistId").GetGuid(), Text(checklist.GetProperty("name"), "ar"),
            Text(checklist.GetProperty("name"), "en"), checklist.GetProperty("versionNumber").GetInt32(), Id(checklist.GetProperty("addedBy"))));
        AssertNow(checklist, "addedAt");
        Assert.Equal([("قسم First words", "First words"), ("قسم Gestures", "Gestures")],
            checklist.GetProperty("sections").EnumerateArray().Select(s => (Text(s.GetProperty("name"), "ar"), Text(s.GetProperty("name"), "en"))));

        // The items of a section of the checklist are together. The one that was there is the same, with its wording, at its
        // place on the checklist.
        Assert.Equal([("Entry EYE", null), ("Entry WORDS", null), ("Points", "First words"), ("Entry NAME", "First words"), ("Claps", "First words"), ("Waves", "Gestures")],
            ItemsOf(added).Select(i => (Text(i, "nameEn"), SectionNameOf(i))));
        Assert.All(ItemsOf(added), i => Assert.Equal(IsNull(i, "checklistSection"), IsNull(i, "checklistId")));
        Assert.All(ItemsOf(added)[2..], i => Assert.Equal(hearing, i.GetProperty("checklistId").GetGuid()));
        JsonElement known = ItemOf(added, w.Entries.Name);
        Assert.Equal((name, "Yes", "سمع اسمه"), (Id(known), Text(known, "answer"), Text(known, "note")));
        Assert.Equal(added.GetProperty("items").GetRawText(), (await GetAsync(w.Huda, SectionUrl(Id(section)))).GetProperty("items").GetRawText());

        Assert.Empty(await ListAsync(w.Mohamed, OptionsOf(section)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "diagnosis.sections.checklist_already_added", TryAddChecklistAsync(w.Mohamed, section, hearing));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryAddChecklistAsync(w.Mohamed, section, hearing, Version(section)));
    }

    [Fact]
    public async Task ThePercentages_CountWhatIsAssessed_AtOrBelowTheAgeTheStudentHadWhenTheDiagnosisStarted()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid talk = w.Entries.SkillArea;
        Guid domain = (await GetAsync(w.Layla, $"{Catalog}/skill-areas/{talk}")).GetProperty("parentId").GetGuid();
        Guid move = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/skill-areas",
            new { code = "MOVE", nameAr = "مدخل MOVE", nameEn = "Entry MOVE", parentId = domain }, HttpStatusCode.Created));
        Guid checklist = await CreateChecklistAsync(w, "EARLY", w.Entries.Speech,
            Item("Points", "Understands", talk, 24), Item("Follows", "Understands", talk, 39), Item("Asks", "Understands", talk, 40), Item("Listens", "Understands", talk),
            Item("Jumps", "Moves", move, 24), Item("Balances", "Moves", move, 24) with { Type = "Rating" },
            Item("Steps", "Moves", move, 24) with { Type = "Quantity", Unit = new { ar = "خطوة", en = "steps" }, Target = 5, Direction = "HigherIsBetter" },
            Item("Sings", "Moves", talk, 24), Item("Skips", "Later", move, 60));

        // Born on 2016-03-10. The diagnosis started on 2019-06-10 in Riyadh, where the day begins three hours before UTC: 39 months.
        await Factory.ExecuteAsync("update diagnosis.educational_diagnoses set \"StartedAt\" = '2019-06-09T21:30:00Z' where \"Id\" = @id", ("id", w.Diagnosis));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Assert.Empty(section.GetProperty("checklists").EnumerateArray());
        Assert.Empty(section.GetProperty("skillAreas").EnumerateArray());

        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));

        // All are there with their ages. One above the age is marked, and one without ages never is.
        Assert.Equal(["Asks", "Skips"], ItemsOf(section).Where(i => Is(i, "isAboveAge")).Select(i => Text(i, "nameEn")));
        Assert.Equal((40, 51), (ItemNamed(section, "Asks").GetProperty("ageFromMonths").GetInt32(), ItemNamed(section, "Asks").GetProperty("ageToMonths").GetInt32()));
        Assert.Equal((24, 60), (ItemOf(section, w.Entries.Eye).GetProperty("ageFromMonths").GetInt32(), ItemOf(section, w.Entries.Eye).GetProperty("ageToMonths").GetInt32()));
        Assert.True(IsNull(ItemNamed(section, "Listens"), "ageFromMonths") && IsNull(ItemNamed(section, "Listens"), "ageToMonths"));
        Assert.Equal([("Understands", null), ("Moves", null), ("Later", null)], SectionPercentages(section));
        Assert.Equal([("TALK", null), ("MOVE", null)], AreaPercentages(section));

        // The rating counts as 40, the quantity misses its target, and the item that no checklist brought counts nowhere.
        section = await SaveAnswersAsync(YesNo("Points", "Yes"), YesNo("Follows", "No"), YesNo("Listens", "No"), YesNo("Jumps", "Yes"),
            Answer(IdOf("Balances"), rating: 4), Answer(IdOf("Steps"), value: 3), YesNo("Sings", "NotAssessed"), Answer(IdOf("Entry EYE"), rating: 10));
        Assert.Equal([("Understands", 33.333333m), ("Moves", 46.666667m), ("Later", null)], SectionPercentages(section));
        Assert.Equal([("TALK", 33.333333m), ("MOVE", 46.666667m)], AreaPercentages(section));

        // Those above the age are filled like the others, and change no percentage.
        section = await SaveAnswersAsync(YesNo("Asks", "Yes"), YesNo("Skips", "No"));
        Assert.Equal(("Yes", "No"), (Text(ItemNamed(section, "Asks"), "answer"), Text(ItemNamed(section, "Skips"), "answer")));
        Assert.Equal([("Understands", 33.333333m), ("Moves", 46.666667m), ("Later", null)], SectionPercentages(section));
        Assert.Equal([("TALK", 33.333333m), ("MOVE", 46.666667m)], AreaPercentages(section));

        await SaveAnswersAsync(YesNo("Sings", "Yes"));
        section = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal([("Understands", 33.333333m), ("Moves", 60m), ("Later", null)], SectionPercentages(section));
        Assert.Equal([("TALK", 50m), ("MOVE", 46.666667m)], AreaPercentages(section));

        // Figures only: a level is for the member to write.
        Assert.All(section.GetProperty("checklists")[0].GetProperty("sections").EnumerateArray(), s => Assert.Equal(["name", "percentage"], PropertiesOf(s)));
        Assert.All(section.GetProperty("skillAreas").EnumerateArray(), a => Assert.Equal(["percentage", "skillArea"], PropertiesOf(a)));

        Guid IdOf(string item) => Id(ItemNamed(section, item));
        object YesNo(string item, string answer) => ChecklistSectionTests.YesNo(IdOf(item), answer, answer == "NotAssessed" ? "لم يرغب" : null);
        Task<JsonElement> SaveAnswersAsync(params object[] answers) => ReadAsync(TrySaveAsync(w.Mohamed, Id(section), answers));
    }

    [Fact]
    public async Task TheDiagnosis_KeepsTheVersionItStartedWith_InEachOfItsSections_WhenANewOneIsLoaded()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid checklist = await CreateChecklistAsync(w, "KEEP", w.Entries.Speech,
            Item("Points", "First words", w.Entries.SkillArea, 24), Item("Waves", "Gestures", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(ItemNamed(section, "Points")), "Yes")]));

        // The checklist can move to another discipline until the catalog hears that it is used: so a second section can take it.
        await SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{checklist}", Checklist("KEEP", w.Entries.Psychology, null), HttpStatusCode.OK);
        Assert.Equal(1, await StartedMessagesAsync());
        await DrainOutboxAsync();
        Assert.True(Is(await GetAsync(w.Layla, $"{Checklists}/{checklist}/versions/1"), "isUsed"));

        byte[] file = ChecklistLoadTestBase.Workbook(
        [
            ChecklistLoadTestBase.Header,
            ["قسم جديد", "New section", "36-47", "بند Points", "Points at two", "Entry TALK", "يفهم", "Understands", null, null, null],
            ["قسم جديد", "New section", "36-47", "بند Nods", "Nods", "Entry TALK", "يفهم", "Understands", null, null, null],
            ["قسم جديد", "New section", "36-47", "بند Claps", "Claps", "Entry TALK", "يفهم", "Understands", null, null, null],
        ]);
        await ChecklistLoadTestBase.UploadAsync(w.Layla, $"{Checklists}/{checklist}/load", Checklist("KEEP", w.Entries.Psychology, null, "Second edition"), file, HttpStatusCode.OK);

        JsonElement after = await GetAsync(w.Mohamed, SectionUrl(Id(section)));
        foreach (string part in new[] { "items", "checklists", "skillAreas" })
        {
            Assert.Equal(section.GetProperty(part).GetRawText(), after.GetProperty(part).GetRawText());
        }

        JsonElement second = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, w.MohamedId);
        Assert.Equal(("Checklist KEEP", 1, 2), OptionOf(Assert.Single(await ListAsync(w.Mohamed, OptionsOf(second)))));
        second = await ReadAsync(TryAddChecklistAsync(w.Mohamed, second, checklist));
        JsonElement kept = Assert.Single(second.GetProperty("checklists").EnumerateArray());
        Assert.Equal(("Checklist KEEP", 1), (Text(kept.GetProperty("name"), "en"), kept.GetProperty("versionNumber").GetInt32()));
        Assert.Equal([("Points", "First words"), ("Waves", "Gestures")], ItemsOf(second)[1..].Select(i => (Text(i, "nameEn"), SectionNameOf(i))));

        // Another diagnosis starts with the version of today.
        Guid student = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        JsonElement others = await PickAsync(w.Huda, await StartAsync(w.Huda, student), w.Entries.Psychology);
        Assert.Equal(("Second edition", 2, 3), OptionOf(Assert.Single(await ListAsync(w.Huda, OptionsOf(others)))));
        others = await ReadAsync(TryAddChecklistAsync(w.Huda, others, checklist));
        Assert.Equal(["Points at two", "Nods", "Claps"], ItemsOf(others)[1..].Select(i => Text(i, "nameEn")));
        await DrainOutboxAsync();
        Assert.True(Is(await GetAsync(w.Layla, $"{Checklists}/{checklist}/versions/2"), "isUsed"));
    }

    [Fact]
    public async Task TheItemsOfAChecklist_FollowTheRulesOfTheSection()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid checklist = await CreateChecklistAsync(w, "RULES", w.Entries.Speech,
            Item("Points", "First words", w.Entries.SkillArea), Item("Waves", "Gestures", w.Entries.SkillArea), Item("Claps", "Gestures", w.Entries.SkillArea));
        Guid later = await CreateChecklistAsync(w, "LATER", w.Entries.Speech, Item("Sings", "Songs", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);

        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYours, TryAddChecklistAsync(manager, section, checklist));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotYours, manager.GetAsync(TestApi.Url(OptionsOf(section))));
        foreach (HttpClient outsider in new[] { w.Omar, teacher })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, TryAddChecklistAsync(outsider, section, checklist));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, outsider.GetAsync(TestApi.Url(OptionsOf(section))));
        }

        // The whole checklist needs no permission, and a single item of it does.
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        Assert.False(Is(section, "canEditItems"));
        Guid points = Id(ItemNamed(section, "Points"));
        foreach (HttpClient filler in new[] { w.Mohamed, w.Huda })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.sections.items_permission", TryRemoveItemAsync(filler, Id(section), points));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.sections.items_permission",
                TryAddItemsAsync(filler, Id(section), ItemNamed(section, "Points").GetProperty("skillItemId").GetGuid()));
        }

        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, IsSigned, TrySaveAsync(w.Mohamed, Id(section), [YesNo(points, "Yes")]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, IsSigned, TryAddChecklistAsync(w.Mohamed, section, later));
        await ReadAsync(TryReturnAsync(w.Huda, Id(section)));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(points, "Yes"), YesNo(Id(ItemNamed(section, "Waves")), "No")]));
        Assert.Equal([("First words", 100m), ("Gestures", 0m)], SectionPercentages(section));

        // One that is taken off counts no more, and a section of the checklist without items is gone.
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        section = await ReadAsync(TryRemoveItemAsync(w.Mohamed, Id(section), points));
        Assert.Equal([("Gestures", 0m)], SectionPercentages(section));
        Assert.Equal([("TALK", 0m)], AreaPercentages(section));

        JsonElement added = Assert.Single(await AuditAsync(w.Ahmed, "SectionChecklist"));
        Assert.Equal(("Create", ApiFactory.Mohamed), (Text(added, "action"), Text(added, "userEmail")));
        Assert.Equal((checklist, 1), (added.GetProperty("newValues").GetProperty("ChecklistId").GetGuid(), added.GetProperty("newValues").GetProperty("VersionNumber").GetInt32()));
        Assert.Contains(await AuditAsync(w.Ahmed, "SectionSkillItem", points), e => Text(e, "action") == "Create" && Text(e, "userEmail") == ApiFactory.Mohamed);

        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpen, TryAddChecklistAsync(w.Mohamed, section, later));
    }

    [Fact]
    public async Task AChecklistOnASection_CannotBeDeletedFromTheCatalog_AlsoBeforeTheCatalogHearsOfIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid checklist = await CreateChecklistAsync(w, "USED", w.Entries.Speech, Item("Points", "First words", w.Entries.SkillArea));
        Guid deleted = await CreateChecklistAsync(w, "GONE", w.Entries.Speech, Item("Waves", "Gestures", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));

        Guid points = ItemNamed(section, "Points").GetProperty("skillItemId").GetGuid();
        foreach (string entry in new[] { $"{Checklists}/{checklist}", $"{Catalog}/skill-items/{points}" })
        {
            JsonElement refused = await SendAsync(w.Layla, HttpMethod.Delete, entry, null, HttpStatusCode.Conflict);
            Assert.Equal(1, Assert.Single(refused.GetProperty("usage").EnumerateArray(), u => Text(u, "kind") == "diagnosis.sections").GetProperty("count").GetInt32());
        }

        // One that is deleted at the same moment is not put on the section.
        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            "delete from catalog.checklist_versions where \"ChecklistId\" = @entry; delete from catalog.definitions where \"Id\" = @entry",
            [("entry", deleted)], () => TryAddChecklistAsync(w.Mohamed, section, deleted));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.checklist_not_offered", Task.FromResult(late));
        Assert.Equal(1, await StartedMessagesAsync());
    }

    [Fact]
    public async Task AChecklistAddedTwiceAtOnce_IsOnTheSectionOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid checklist = await CreateChecklistAsync(w, "ONCE", w.Entries.Speech, Item("Points", "First words", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);

        HttpResponseMessage[] answers = await SendTogetherAsync(w.Diagnosis,
            () => TryAddChecklistAsync(w.Mohamed, section, checklist), () => TryAddChecklistAsync(w.Huda, section, checklist));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        section = await GetAsync(w.Mohamed, SectionUrl(Id(section)));
        Assert.Single(section.GetProperty("checklists").EnumerateArray());
        Assert.Equal(4, ItemsOf(section).Length);
        Assert.Equal(1, await StartedMessagesAsync());
    }

    [Fact]
    public async Task AnItemOfTwoChecklists_IsOnTheSectionOnce_AtItsPlaceOnTheLastOneAdded_AndCountsInBoth()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid first = await CreateChecklistAsync(w, "FIRST", w.Entries.Speech,
            Item("Points", "Words", w.Entries.SkillArea), Item("Waves", "Words", w.Entries.SkillArea), Item("Sits", "Posture", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, first));
        JsonElement points = ItemNamed(section, "Points");
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(points), "Yes"), YesNo(Id(ItemNamed(section, "Waves")), "No")]));
        Assert.Equal([(first, "Words", 50m), (first, "Posture", null)], ChecklistPercentages(section));

        // A section of the same name on another checklist is another section.
        Guid second = await CreateChecklistAsync(w, "SECOND", w.Entries.Speech,
            Item("Claps", "Words", w.Entries.SkillArea), Item("Points", "Gestures", w.Entries.SkillArea) with { Id = points.GetProperty("skillItemId").GetGuid() });
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, second));

        Assert.Equal([("Waves", first, "Words"), ("Sits", first, "Posture"), ("Claps", second, "Words"), ("Points", second, "Gestures")],
            ItemsOf(section)[3..].Select(i => (Text(i, "nameEn"), i.GetProperty("checklistId").GetGuid(), SectionNameOf(i))));
        Assert.Equal((Id(points), "Yes"), (Id(ItemNamed(section, "Points")), Text(ItemNamed(section, "Points"), "answer")));

        // The first checklist stays as it was. In the skill area the item counts once: with two it would be two thirds.
        Assert.Equal([(first, "Words", 50m), (first, "Posture", null), (second, "Words", null), (second, "Gestures", 100m)], ChecklistPercentages(section));
        Assert.Equal([("TALK", 50m)], AreaPercentages(section));

        // One answer counts in both.
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(points), "No")]));
        Assert.Equal([(first, "Words", 0m), (first, "Posture", null), (second, "Words", null), (second, "Gestures", 0m)], ChecklistPercentages(section));
        Assert.Equal([("TALK", 0m)], AreaPercentages(section));
        Assert.Equal(section.GetProperty("checklists").GetRawText(), (await GetAsync(w.Huda, SectionUrl(Id(section)))).GetProperty("checklists").GetRawText());
    }

    [Fact]
    public async Task AnItemOfAChecklistThatIsTakenOff_IsOnOffer_AndComesBackToItsPlaceOnTheChecklist()
    {
        using SectionWorld w = await SectionWorldAsync();
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);

        // NAME is linked to autism as well, and EYE is in the standard set and on no checklist. The checklist renames NAME in the
        // catalog, and the section keeps the wording it was picked with.
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        Guid checklist = await CreateChecklistAsync(w, "BACK", w.Entries.Speech,
            Item("Points", "First words", w.Entries.SkillArea), Item("Name", "First words", w.Entries.SkillArea) with { Id = w.Entries.Name },
            Item("Claps", "Gestures", w.Entries.SkillArea));
        await CreateChecklistAsync(w, "ELSEWHERE", w.Entries.Speech, Item("Sings", "Songs", w.Entries.SkillArea));
        Guid sings = await Factory.ScalarAsync<Guid>("select \"Id\" from catalog.definitions where \"NameEn\" = 'Sings'");
        string options = $"{SectionUrl(Id(section))}/item-options";
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        Assert.Empty(await ListAsync(w.Mohamed, options));
        (JsonElement points, JsonElement name) = (ItemNamed(section, "Points"), ItemNamed(section, "Entry NAME"));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section),
            [YesNo(Id(points), "Yes"), YesNo(Id(name), "No"), YesNo(Id(ItemNamed(section, "Claps")), "Yes")]));
        Assert.Equal([("First words", 50m), ("Gestures", 100m)], SectionPercentages(section));

        foreach (Guid item in new[] { Id(points), Id(name), Id(ItemOf(section, w.Entries.Eye)) })
        {
            section = await ReadAsync(TryRemoveItemAsync(w.Mohamed, Id(section), item));
        }

        Assert.Equal([("Gestures", 100m)], SectionPercentages(section));

        // The section keeps the version it has, whatever becomes of the checklist.
        await SendAsync(w.Layla, HttpMethod.Post, $"{Checklists}/{checklist}/deactivate", null, HttpStatusCode.OK);
        JsonElement[] offered = await ListAsync(w.Mohamed, options);
        Assert.Equal(["Entry EYE", "Entry NAME", "Points"], offered.Select(o => Text(o, "nameEn")).Order(StringComparer.Ordinal));
        JsonElement option = offered.Single(o => Text(o, "nameEn") == "Points");
        Guid skillItem = points.GetProperty("skillItemId").GetGuid();
        Assert.Equal((skillItem, "بند Points", "YesNo", "TALK"),
            (option.GetProperty("skillItemId").GetGuid(), Text(option, "nameAr"), Text(option, "type"), Text(option.GetProperty("skillArea"), "code")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.item_not_offered", TryAddItemsAsync(w.Mohamed, Id(section), skillItem, sings));

        // Added in another order than that of the checklist.
        await ReadAsync(TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Eye));
        section = await ReadAsync(TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Name, skillItem));

        Assert.Equal([("Entry WORDS", null), ("Points", "First words"), ("Entry NAME", "First words"), ("Claps", "Gestures"), ("Entry EYE", null)],
            ItemsOf(section).Select(i => (Text(i, "nameEn"), SectionNameOf(i))));
        (JsonElement pointsAgain, JsonElement nameAgain) = (ItemNamed(section, "Points"), ItemNamed(section, "Entry NAME"));
        foreach ((JsonElement before, JsonElement after) in new[] { (points, pointsAgain), (name, nameAgain) })
        {
            Assert.NotEqual(Id(before), Id(after));
            Assert.Equal((checklist, true), (after.GetProperty("checklistId").GetGuid(), IsNull(after, "answer")));
        }

        Assert.Equal([("First words", null), ("Gestures", 100m)], SectionPercentages(section));
        Assert.Empty(await ListAsync(w.Mohamed, options));

        // It is a full item of the checklist again: in the percentages, and with a default proposal when it is a weak point.
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(pointsAgain), "No"), YesNo(Id(nameAgain), "Yes")]));
        Assert.Equal([("First words", 50m), ("Gestures", 100m)], SectionPercentages(section));
        Assert.Equal(Id(pointsAgain), Assert.Single(section.GetProperty("defaultProposals").EnumerateArray()).GetProperty("itemId").GetGuid());

        // The place of the last item is kept for it too, while another item is added.
        Guid claps = ItemNamed(section, "Claps").GetProperty("skillItemId").GetGuid();
        foreach (string taken in new[] { "Entry EYE", "Claps" })
        {
            section = await ReadAsync(TryRemoveItemAsync(w.Mohamed, Id(section), Id(ItemNamed(section, taken))));
        }

        await ReadAsync(TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Eye));
        section = await ReadAsync(TryAddItemsAsync(w.Mohamed, Id(section), claps));
        Assert.Equal(["Entry WORDS", "Points", "Entry NAME", "Claps", "Entry EYE"], ItemsOf(section).Select(i => Text(i, "nameEn")));
    }

    [Fact]
    public async Task AnItemThatComesBackWithAnotherChecklist_CountsInTheFirstOneAgain()
    {
        using SectionWorld w = await SectionWorldAsync();
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        Guid first = await CreateChecklistAsync(w, "FIRST", w.Entries.Speech,
            Item("Points", "Words", w.Entries.SkillArea), Item("Waves", "Words", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, first));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(ItemNamed(section, "Waves")), "No")]));
        JsonElement points = ItemNamed(section, "Points");
        await ReadAsync(TryRemoveItemAsync(w.Mohamed, Id(section), Id(points)));

        Guid second = await CreateChecklistAsync(w, "SECOND", w.Entries.Speech,
            Item("Points", "Gestures", w.Entries.SkillArea) with { Id = points.GetProperty("skillItemId").GetGuid() });
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, second));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(ItemNamed(section, "Points")), "Yes")]));

        Assert.Equal([("Waves", first), ("Points", second)], ItemsOf(section)[3..].Select(i => (Text(i, "nameEn"), i.GetProperty("checklistId").GetGuid())));
        Assert.Equal([(first, "Words", 50m), (second, "Gestures", 100m)], ChecklistPercentages(section));
    }

    private static (string? Name, int Version, int Items) OptionOf(JsonElement option) =>
        (Text(option, "nameEn"), option.GetProperty("versionNumber").GetInt32(), option.GetProperty("itemCount").GetInt32());

    /// <summary>How often the catalog was told, or will be, that a diagnosis started with a checklist.</summary>
    private Task<long> StartedMessagesAsync() =>
        Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%DiagnosisStartedWithChecklist%'");

    private static (string?, decimal?)[] SectionPercentages(JsonElement section) =>
    [
        .. Assert.Single(section.GetProperty("checklists").EnumerateArray()).GetProperty("sections").EnumerateArray()
            .Select(s => (Text(s.GetProperty("name"), "en"), Percentage(s))),
    ];

    /// <summary>Those of every checklist on the section.</summary>
    private static (Guid, string?, decimal?)[] ChecklistPercentages(JsonElement section) =>
    [
        .. section.GetProperty("checklists").EnumerateArray().SelectMany(c => c.GetProperty("sections").EnumerateArray()
            .Select(s => (c.GetProperty("checklistId").GetGuid(), Text(s.GetProperty("name"), "en"), Percentage(s)))),
    ];

    private static (string?, decimal?)[] AreaPercentages(JsonElement section) =>
        [.. section.GetProperty("skillAreas").EnumerateArray().Select(a => (Text(a.GetProperty("skillArea"), "code"), Percentage(a)))];

    /// <summary>The number is exact, so a third is compared to six places.</summary>
    private static decimal? Percentage(JsonElement of) => IsNull(of, "percentage") ? null : Math.Round(of.GetProperty("percentage").GetDecimal(), 6);

    private static string[] PropertiesOf(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    private static string OptionsOf(JsonElement section) => $"{SectionUrl(Id(section))}/checklist-options";

    /// <summary>The section of the checklist the item is on, null for none.</summary>
    private static string? SectionNameOf(JsonElement item) => IsNull(item, "checklistSection") ? null : Text(item.GetProperty("checklistSection"), "en");
}
