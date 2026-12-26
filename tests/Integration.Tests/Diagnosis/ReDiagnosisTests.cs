using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 77: a re-diagnosis starts from the last approved diagnosis and shows each result then and now.</summary>
public sealed class ReDiagnosisTests(ApiFactory factory) : ReDiagnosisTestBase(factory)
{
    [Fact]
    public async Task ASupervisor_StartsAReDiagnosis_WithTheSectionsAndItemsOfTheLastApprovedOne_Unanswered()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, 8));
        await ApproveAsync(s);
        await DrainOutboxAsync();
        string approved = (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetRawText();
        string approvedSection = (await GetAsync(w.Huda, SectionUrl(s.Section))).GetRawText();
        string signedOn = InDays(0);

        HttpResponseMessage answer = await TryStartAgainAsync(w.Huda, w.Student);

        JsonElement started = await ReadAsync(Task.FromResult(answer), HttpStatusCode.Created);
        Assert.Equal($"\"{Version(started)}\"", answer.Headers.ETag!.Tag);
        Assert.Equal(DiagnosisUrl(Id(started)), answer.Headers.Location!.ToString());
        Assert.Equal(("ReDiagnosis", "InProgress", w.Diagnosis),
            (Text(started, "purpose"), Text(started, "state"), started.GetProperty("previousDiagnosisId").GetGuid()));
        Assert.Equal((7, false), (started.GetProperty("weakPointLine").GetInt32(), Is(started, "isLineOverridden")));
        Assert.All(["referralId", "consent", "tellGuardian", "result"], p => Assert.True(IsNull(started, p), p));
        Assert.Equal(await HudaIdAsync(), Id(started.GetProperty("startedBy")));
        AssertNow(started, "startedAt");
        JsonElement summary = Assert.Single(SectionsOf(started));
        Assert.Equal(("Open", 0, 3, w.MohamedId),
            (Text(summary, "state"), summary.GetProperty("answered").GetInt32(), summary.GetProperty("itemCount").GetInt32(), Id(summary.GetProperty("assignee"))));

        // The same items in the same order, with the result of then and none of now.
        JsonElement section = await GetAsync(w.Mohamed, SectionUrl(Id(summary)));
        Assert.Equal(ItemsOf(JsonElement.Parse(approvedSection)).Select(i => i.GetProperty("skillItemId").GetGuid()),
            ItemsOf(section).Select(i => i.GetProperty("skillItemId").GetGuid()));
        Assert.All(ItemsOf(section), i => Assert.All(["rating", "value", "answer", "note", "proposal", "decision"], p => Assert.True(IsNull(i, p), p)));
        Assert.Equal((6, null, null, true, signedOn), EarlierOf(ItemOf(section, w.Entries.Eye)));
        Assert.Equal((null, 19m, null, true, signedOn), EarlierOf(ItemOf(section, w.Entries.Words)));
        Assert.Equal((null, null, "No", true, signedOn), EarlierOf(ItemOf(section, w.Entries.Name)));
        JsonElement words = ItemOf(section, w.Entries.Words);
        Assert.Equal((20m, "HigherIsBetter", "words", "TALK"),
            (words.GetProperty("target").GetDecimal(), Text(words, "direction"), Text(words.GetProperty("unit"), "en"), Text(words.GetProperty("skillArea"), "code")));
        Assert.All(["observations", "strengths", "needs", "note", "outsideReport", "signedBy"], p => Assert.True(IsNull(section, p), p));
        Assert.Empty(section.GetProperty("tools").EnumerateArray());

        // The one who gets the section again is told, and the approved diagnosis is as it was.
        await DrainOutboxAsync();
        Assert.Contains(await ToldAsync(w.Mohamed, "diagnosis.section_to_fill"), n => Text(n, "link") == $"/diagnosis/sections/{Id(section)}");
        Assert.Equal(approved, (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetRawText());
        Assert.Equal(approvedSection, (await GetAsync(w.Huda, SectionUrl(s.Section))).GetRawText());
        Assert.All(ItemsOf(JsonElement.Parse(approvedSection)), i => Assert.True(IsNull(i, "earlier")));
        Assert.True(IsNull(JsonElement.Parse(approved), "previousDiagnosisId"));
    }

    [Fact]
    public async Task AReDiagnosis_IsFilledSignedReturnedAndApproved_LikeAFirstDiagnosis_AndTheNextOneStartsFromIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveAsync(await SubmitAsync(w));
        string first = (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetRawText();
        JsonElement started = await StartAgainAsync(w.Huda, w.Student);
        JsonElement section = await SectionOfAsync(w.Mohamed, started, w.Entries.Speech);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));

        // The new answers count, and those of last time stay beside them.
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 9), Answer(words, value: 15), YesNo(name, "Yes")], observations: "تحسن النطق."));
        Assert.Equal([(9, false, 6), (null, true, null), (null, false, null)],
            new[] { w.Entries.Eye, w.Entries.Words, w.Entries.Name }.Select(i => ItemOf(section, i))
                .Select(i => (IsNull(i, "rating") ? (int?)null : i.GetProperty("rating").GetInt32(), Is(i, "isWeakPoint"), EarlierOf(i).Rating)));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.sections.weak_points_undecided", TrySignAsync(w.Mohamed, Id(section)));
        object[] proposals = [Propose(words, "AddToIep", 1)];
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section), proposals));
        Assert.Equal("Submitted", Text(await GetAsync(w.Huda, DiagnosisUrl(Id(started))), "state"));
        await ReadAsync(TryReturnAsync(w.Huda, Id(section)));
        Assert.Equal("InProgress", Text(await GetAsync(w.Huda, DiagnosisUrl(Id(started))), "state"));
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section), proposals));
        await ReviewAsync(w.Huda, Id(started));

        JsonElement approved = await ReadAsync(TryApproveAsync(w.Huda, Id(started),
            Approval(w.World.Catalog.Sensory, [new { itemId = words, decision = "AddToIep", priority = 1, note = (string?)null, isNoteInternal = false }], "NotEligible")));

        Assert.Equal(("Approved", "ReDiagnosis", "NotEligible"), (Text(approved, "state"), Text(approved, "purpose"), Text(approved.GetProperty("result"), "outcome")));
        Assert.Equal(1, await Factory.ScalarAsync<long>("""
            select count(*) from shared.outbox_messages where type like '%EducationalDiagnosisApproved%'
                and content::json ->> 'purpose' = 'ReDiagnosis' and content::json ->> 'outcome' = 'NotEligible'
            """));
        JsonElement current = (await PageAsync(w.Huda, w.Student)).GetProperty("current");
        Assert.Equal((Id(started), "SENS"), (current.GetProperty("educationalDiagnosisId").GetGuid(), Text(current.GetProperty("category"), "code")));

        // The first one is still there to read, as it was approved.
        Assert.Equal([(Id(started), "ReDiagnosis"), (w.Diagnosis, "FirstDiagnosis")],
            (await ListAsync(w.Mohamed, $"{Diagnosis}/students/{w.Student}/educational-diagnoses")).Select(d => (Id(d), Text(d, "purpose")!)));
        Assert.Equal(first, (await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))).GetRawText());

        JsonElement next = await StartAgainAsync(w.Huda, w.Student);
        Assert.Equal(Id(started), next.GetProperty("previousDiagnosisId").GetGuid());
        JsonElement nextSection = await SectionOfAsync(w.Huda, next, w.Entries.Speech);
        Assert.Equal((9, null, null, false, InDays(0)), EarlierOf(ItemOf(nextSection, w.Entries.Eye)));
        Assert.True(IsNull(nextSection, "observations"));
    }

    [Fact]
    public async Task AChecklist_KeepsItsVersion_UnlessTheSupervisorChoosesTheNewOne_WhichThenStays()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid checklist = await CreateChecklistAsync(w, "KEEP", w.Entries.Speech,
            Item("Points", "First words", w.Entries.SkillArea), Item("Waves", "Gestures", w.Entries.SkillArea));
        Guid unchanged = await CreateChecklistAsync(w, "SAME", w.Entries.Speech, Item("Claps", "Gestures", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, unchanged));
        Guid points = ItemNamed(section, "Points").GetProperty("skillItemId").GetGuid();
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(ItemNamed(section, "Points")), "Yes"), YesNo(Id(ItemNamed(section, "Waves")), "NotAssessed", "غائب")]));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));
        await DrainOutboxAsync();
        await SaveChecklistAsync("Second edition", Item("Points at two", "First words", w.Entries.SkillArea) with { Id = points }, Item("Nods", "Gestures", w.Entries.SkillArea));

        // An empty list keeps every version.
        JsonElement kept = await StartAgainAsync(w.Huda, w.Student);
        section = await SectionOfAsync(w.Huda, kept, w.Entries.Speech);
        Assert.Equal([(checklist, 1), (unchanged, 1)], VersionsOf(section));
        Assert.Equal(["Entry EYE", "Entry NAME", "Entry WORDS", "Points", "Waves", "Claps"], ItemsOf(section).Select(i => Text(i, "nameEn")));
        Assert.Equal((null, null, "Yes", false, InDays(0)), EarlierOf(ItemNamed(section, "Points")));
        Assert.Equal("NotAssessed", EarlierOf(ItemNamed(section, "Waves")).Answer);
        Assert.True(IsNull(ItemNamed(section, "Claps"), "earlier"));
        await ReadAsync(TryCancelAsync(w.Huda, Id(kept)));

        foreach (Guid other in new[] { w.Entries.Eye, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.educational_diagnoses.checklist_not_used", TryStartAgainAsync(w.Huda, w.Student, checklist, other));
        }

        // The item that was in the old version keeps its result, and the one that is no longer in it is gone. A checklist
        // without a newer version stays as it is.
        section = await SectionOfAsync(w.Huda, await StartAgainAsync(w.Huda, w.Student, checklist, unchanged), w.Entries.Speech);
        Assert.Equal([(checklist, 2), (unchanged, 1)], VersionsOf(section));
        Assert.Equal(["Claps", "Entry EYE", "Entry NAME", "Entry WORDS", "Nods", "Points at two"], ItemsOf(section).Select(i => Text(i, "nameEn")).Order(StringComparer.Ordinal));
        Assert.Equal((points, "Yes"), (ItemNamed(section, "Points at two").GetProperty("skillItemId").GetGuid(), EarlierOf(ItemNamed(section, "Points at two")).Answer));
        Assert.True(IsNull(ItemNamed(section, "Nods"), "earlier"));
        string items = section.GetProperty("items").GetRawText();

        // The catalog heard that the version is used: what comes after it is a third one, and the re-diagnosis stays with its own.
        await DrainOutboxAsync();
        await SaveChecklistAsync("Third edition", Item("Jumps", "Gestures", w.Entries.SkillArea));
        section = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal([(checklist, 2), (unchanged, 1)], VersionsOf(section));
        Assert.Equal(items, section.GetProperty("items").GetRawText());

        Task SaveChecklistAsync(string name, params CheckItem[] content) =>
            SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{checklist}", Checklist("KEEP", w.Entries.Speech, content, name), HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnItemOfTwoChecklists_StaysOnTheOneThatKeepsItsVersion_WhenOnlyTheOtherIsRenewed(bool isTheFirstRenewed)
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid first = await CreateChecklistAsync(w, "FIRST", w.Entries.Speech, Item("Points", "Words", w.Entries.SkillArea), Item("Waves", "Words", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, first));
        Guid points = ItemNamed(section, "Points").GetProperty("skillItemId").GetGuid();
        Guid second = await CreateChecklistAsync(w, "SECOND", w.Entries.Speech,
            Item("Claps", "Gestures", w.Entries.SkillArea), Item("Points", "Gestures", w.Entries.SkillArea) with { Id = points });
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, second));
        Guid renewed = isTheFirstRenewed ? first : second;
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(ItemNamed(section, "Points")), "Yes")]));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));
        await DrainOutboxAsync();
        await SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{renewed}",
            Checklist(isTheFirstRenewed ? "FIRST" : "SECOND", w.Entries.Speech, [Item("Nods", "Gestures", w.Entries.SkillArea)], "Second edition"), HttpStatusCode.OK);

        section = await SectionOfAsync(w.Huda, await StartAgainAsync(w.Huda, w.Student, renewed), w.Entries.Speech);

        Assert.Equal(isTheFirstRenewed ? [(first, 2), (second, 1)] : [(first, 1), (second, 2)], VersionsOf(section));
        Assert.Equal(isTheFirstRenewed ? [("Claps", second), ("Points", second), ("Nods", first)] : [("Points", first), ("Waves", first), ("Nods", second)],
            ItemsOf(section)[3..].Select(i => (Text(i, "nameEn")!, i.GetProperty("checklistId").GetGuid())));
        Assert.Equal("Yes", EarlierOf(ItemNamed(section, "Points")).Answer);
    }

    [Fact]
    public async Task AnItemThatWasOnTheSectionByItself_Stays_WhenANewVersionOfItsChecklistNoLongerHasIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);

        // EYE is in the standard set, NAME is linked to autism, and someone adds HIDDEN by hand.
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{w.Entries.Hidden}", null, HttpStatusCode.NoContent);
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        await ReadAsync(TryAddItemsAsync(w.Mohamed, Id(section), w.Entries.Hidden));
        Guid checklist = await CreateChecklistAsync(w, "RENEW", w.Entries.Speech,
            Item("Entry EYE", "Looks", w.Entries.SkillArea) with { Id = w.Entries.Eye, Type = "Rating" },
            Item("Entry NAME", "Words", w.Entries.SkillArea) with { Id = w.Entries.Name },
            Item("Entry HIDDEN", "Words", w.Entries.SkillArea) with { Id = w.Entries.Hidden, Type = "Rating" },
            Item("Waves", "Words", w.Entries.SkillArea));
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        Assert.Equal(["Entry WORDS", "Entry EYE", "Entry NAME", "Entry HIDDEN", "Waves"], ItemsOf(section).Select(i => Text(i, "nameEn")));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(Id(ItemOf(section, w.Entries.Eye)), rating: 8)]));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));
        await DrainOutboxAsync();
        await SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{checklist}",
            Checklist("RENEW", w.Entries.Speech, [Item("Nods", "Words", w.Entries.SkillArea)], "Second edition"), HttpStatusCode.OK);

        section = await SectionOfAsync(w.Huda, await StartAgainAsync(w.Huda, w.Student, checklist), w.Entries.Speech);

        Assert.Equal([(checklist, 2)], VersionsOf(section));
        Assert.Equal([("Entry WORDS", null), ("Entry EYE", null), ("Entry NAME", null), ("Entry HIDDEN", null), ("Nods", checklist)],
            ItemsOf(section).Select(i => (Text(i, "nameEn")!, IsNull(i, "checklistId") ? (Guid?)null : i.GetProperty("checklistId").GetGuid())));
        Assert.Equal(8, EarlierOf(ItemOf(section, w.Entries.Eye)).Rating);
    }

    [Fact]
    public async Task TheStudentsAge_IsTheOneOnTheDayTheReDiagnosisStarted()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid checklist = await CreateChecklistAsync(w, "AGES", w.Entries.Speech, Item("Asks", "Understands", w.Entries.SkillArea, 40));

        // Born on 2016-03-10, so 39 months old then.
        await Factory.ExecuteAsync("update diagnosis.educational_diagnoses set \"StartedAt\" = '2019-06-10T09:00:00Z' where \"Id\" = @id", ("id", w.Diagnosis));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(ItemNamed(section, "Asks")), "No")]));
        Assert.Equal((true, false), (Is(ItemNamed(section, "Asks"), "isAboveAge"), Is(ItemNamed(section, "Asks"), "isWeakPoint")));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));

        section = await SectionOfAsync(w.Mohamed, await StartAgainAsync(w.Huda, w.Student), w.Entries.Speech);
        section = await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(ItemNamed(section, "Asks")), "No")]));

        JsonElement asks = ItemNamed(section, "Asks");
        Assert.Equal((false, true), (Is(asks, "isAboveAge"), Is(asks, "isWeakPoint")));
        Assert.Equal((null, null, "No", false, InDays(0)), EarlierOf(asks));
    }

    [Fact]
    public async Task TheSectionOfSomeoneWhoLeftTheCareTeam_IsForTheSupervisorsToFill()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveAsync(await SubmitAsync(w));
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);

        JsonElement started = await StartAgainAsync(w.Huda, w.Student);

        JsonElement section = await SectionOfAsync(w.Huda, started, w.Entries.Speech);
        Assert.True(IsNull(section, "assignee"));
        Assert.True(Is(section, "canFill"));
        Assert.DoesNotContain(w.MohamedId, await MembersAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFoundCode, w.Mohamed.GetAsync(TestApi.Url(SectionUrl(Id(section)))));
    }

    [Fact]
    public async Task SomeoneTakenOffTheCareTeamAtTheSameMoment_GetsNoSection_AndIsNotPutBackOnIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ApproveAsync(await SubmitAsync(w));
        await DrainOutboxAsync();

        // Held as for every change of one person on one care team (AdvisoryLocks.LockPairAsync).
        long pair = BitConverter.ToInt64(w.Student.ToByteArray(), 0) ^ BitConverter.ToInt64(w.MohamedId.ToByteArray(), 8);
        HttpResponseMessage answer = await Factory.SendWhileAnotherCommitsAsync(
            """
            select pg_advisory_xact_lock(@pair);
            update diagnosis.student_care_team_members set "RemovedAt" = now(), "RemovedBy" = @by where "StudentId" = @student and "RemovedAt" is null
            """,
            [("pair", pair), ("by", await HudaIdAsync()), ("student", w.Student)], () => TryStartAgainAsync(w.Huda, w.Student));

        JsonElement started = await ReadAsync(Task.FromResult(answer), HttpStatusCode.Created);
        Assert.True(IsNull(await SectionOfAsync(w.Huda, started, w.Entries.Speech), "assignee"));
        Assert.Empty(await MembersAsync(w.Huda, w.Student));
        Assert.Equal(0, await Factory.ScalarAsync<long>(
            "select count(*) from shared.outbox_messages where processed_utc is null and type like '%SectionAssigned%'"));
    }

    [Fact]
    public async Task TheEarlierResult_TellsWhatTheItemAskedThen_WhenTheNewVersionAsksItOtherwise()
    {
        using SectionWorld w = await SectionWorldAsync();
        CheckItem steps = Item("Steps", "Moves", w.Entries.SkillArea) with
        {
            Type = "Quantity", Unit = new { ar = "خطوة", en = "steps" }, Target = 5, Direction = "HigherIsBetter",
        };
        Guid checklist = await CreateChecklistAsync(w, "MOVES", w.Entries.Speech, steps);
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        JsonElement asked = ItemNamed(section, "Steps");
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(Id(asked), value: 6), Answer(Id(ItemOf(section, w.Entries.Eye)), rating: 9)]));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));
        await DrainOutboxAsync();
        await SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{checklist}", Checklist("MOVES", w.Entries.Speech,
        [
            steps with
            {
                Id = asked.GetProperty("skillItemId").GetGuid(), Unit = new { ar = "ثانية", en = "seconds" }, Target = 30, Direction = "LowerIsBetter",
            },
        ]), HttpStatusCode.OK);

        section = await SectionOfAsync(w.Huda, await StartAgainAsync(w.Huda, w.Student, checklist), w.Entries.Speech);

        JsonElement now = ItemNamed(section, "Steps");
        JsonElement earlier = now.GetProperty("earlier");
        Assert.Equal(("Quantity", "ثانية", "seconds", 30m, "LowerIsBetter"), AskedOf(now));
        Assert.Equal(("Quantity", "خطوة", "steps", 5m, "HigherIsBetter"), AskedOf(earlier));
        Assert.Equal((6m, false), (earlier.GetProperty("value").GetDecimal(), Is(earlier, "isWeakPoint")));
        Assert.Equal(("Rating", null, null, null, null), AskedOf(ItemOf(section, w.Entries.Eye).GetProperty("earlier")));

        static (string? Type, string? UnitAr, string? UnitEn, decimal? Target, string? Direction) AskedOf(JsonElement of) =>
            (Text(of, "type"), IsNull(of, "unit") ? null : Text(of.GetProperty("unit"), "ar"), IsNull(of, "unit") ? null : Text(of.GetProperty("unit"), "en"),
                IsNull(of, "target") ? null : of.GetProperty("target").GetDecimal(), Text(of, "direction"));
    }

    [Fact]
    public async Task TheEarlierResults_ComeWithTheWordingOfTheRatingsOfThen_BesideThatOfTheSectionItself()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid psychology = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology));
        await ReadAsync(TrySignAsync(w.Huda, psychology));
        Submitted s = await SubmitAsync(w);
        await ApproveAsync(s);
        JsonElement first = await GetAsync(w.Huda, SectionUrl(s.Section));
        Assert.True(IsNull(first, "earlierRatingMeanings"));

        await RewordAsync(w, "Some help");
        JsonElement started = await StartAgainAsync(w.Huda, w.Student);

        JsonElement speech = await SectionOfAsync(w.Huda, started, w.Entries.Speech);
        Assert.Equal(("Some help", "Partial help"), (WordingOf(speech), WordingOf(speech, "earlierRatingMeanings")));
        Assert.Equal(first.GetProperty("ratingMeanings").GetRawText(), speech.GetProperty("earlierRatingMeanings").GetRawText());

        // Nothing was answered in Psychology.
        Assert.True(IsNull(await SectionOfAsync(w.Huda, started, w.Entries.Psychology), "earlierRatingMeanings"));

        // Signed, each keeps its own.
        await ReadAsync(TrySignAsync(w.Huda, Id(speech)));
        await RewordAsync(w, "A little help");
        speech = await GetAsync(w.Huda, SectionUrl(Id(speech)));
        Assert.Equal(("Some help", "Partial help"), (WordingOf(speech), WordingOf(speech, "earlierRatingMeanings")));

        // The earlier one was signed before the wording was kept.
        await Factory.ExecuteAsync("""update diagnosis.sections set "RatingMeanings" = null where "Id" = @section""", ("section", s.Section));
        speech = await GetAsync(w.Huda, SectionUrl(Id(speech)));
        Assert.Equal(("Some help", "A little help"), (WordingOf(speech), WordingOf(speech, "earlierRatingMeanings")));
    }

    [Fact]
    public async Task OnlyASupervisorOfTheStudent_StartsAReDiagnosis_AndTheHeadSupervisorInAnyBranch()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await JoinCareTeamAsync(w.World, ApiFactory.Mohamed);
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);

        foreach (HttpClient reader in new[] { w.Mohamed, manager, coordinator, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, DiagnosisSupervisorOnly, TryStartAgainAsync(reader, w.Student));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, DiagnosisSupervisorOnly, TryOptionsAsync(reader, w.Student));
        }

        foreach (HttpClient outsider in new[] { w.Omar, teacher, guardian })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, TryStartAgainAsync(outsider, w.Student));
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, TryOptionsAsync(outsider, w.Student));
        }

        using HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await TryStartAgainAsync(anonymous, w.Student)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TryOptionsAsync(anonymous, w.Student)).StatusCode);

        JsonElement started = await StartAgainAsync(w.Layla, w.Student);
        JsonElement created = Assert.Single(await AuditAsync(w.Ahmed, "EducationalDiagnosis", Id(started)));
        Assert.Equal(("Create", "layla@masara.test"), (Text(created, "action"), Text(created, "userEmail")));
        Assert.Equal(w.Diagnosis, created.GetProperty("newValues").GetProperty("PreviousDiagnosisId").GetGuid());
    }

    [Fact]
    public async Task AReDiagnosis_NeedsAnApprovedDiagnosis_AndNoOpenOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        await AssertInvalidAsync(SendVersionedAsync(w.Huda, HttpMethod.Post, ReDiagnosesOf(w.Student), new { }, null), "useNewVersionOf");
        await AssertRefusedAsync(HttpStatusCode.Conflict, NoApproved, TryStartAgainAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NoApproved, TryOptionsAsync(w.Huda, w.Student));
        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NoApproved, TryStartAgainAsync(w.Huda, w.Student));
        await ApproveEmptyAsync(w, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental);

        // Another one is started at the same moment, and is held just before its commit.
        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            """
            insert into diagnosis.educational_diagnoses ("Id", "StudentId", "Purpose", "State", "StartedBy", "StartedAt")
            values (gen_random_uuid(), @student, 'FirstDiagnosis', 'InProgress', gen_random_uuid(), now())
            """, [("student", w.Student)], () => TryStartAgainAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyOpen, Task.FromResult(late));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyOpen, TryStartAgainAsync(w.Huda, w.Student));
    }

    [Fact]
    public async Task TheOptions_ShowTheChecklistsOfTheLastApprovedDiagnosis_AndWhichHaveANewerVersion()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid renewed = await CreateChecklistAsync(w, "KEEP", w.Entries.Speech, Item("Points", "First words", w.Entries.SkillArea));
        Guid unchanged = await CreateChecklistAsync(w, "SAME", w.Entries.Speech, Item("Claps", "Gestures", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        foreach (Guid checklist in new[] { renewed, unchanged })
        {
            await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        }

        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));
        JsonElement approved = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        await DrainOutboxAsync();
        await SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{renewed}",
            Checklist("KEEP", w.Entries.Speech, [Item("Nods", "Gestures", w.Entries.SkillArea)], "Second edition"), HttpStatusCode.OK);

        JsonElement options = await ReadAsync(TryOptionsAsync(w.Huda, w.Student));

        Assert.Equal(w.Diagnosis, options.GetProperty("fromDiagnosisId").GetGuid());
        Assert.Equal(Text(approved.GetProperty("result"), "approvedAt"), Text(options, "approvedAt"));
        Assert.True(IsNull(options, "openDiagnosisId"));
        Assert.Equal([(renewed, "قائمة KEEP", "Checklist KEEP", 1, 2), (unchanged, "قائمة SAME", "Checklist SAME", 1, null)],
            options.GetProperty("checklists").EnumerateArray().Select(c => (c.GetProperty("checklistId").GetGuid(), Text(c.GetProperty("name"), "ar")!,
                Text(c.GetProperty("name"), "en")!, c.GetProperty("usedVersion").GetInt32(), IsNull(c, "newerVersion") ? (int?)null : c.GetProperty("newerVersion").GetInt32())));

        Guid open = Id(await StartAgainAsync(w.Huda, w.Student));
        options = await ReadAsync(TryOptionsAsync(w.Layla, w.Student));
        Assert.Equal((w.Diagnosis, open), (options.GetProperty("fromDiagnosisId").GetGuid(), options.GetProperty("openDiagnosisId").GetGuid()));
    }

    [Fact]
    public async Task AReferralAcceptedAfterAnApprovedDiagnosis_StartsAReDiagnosis_AsASupervisorWould()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await ApproveAsync(await SubmitAsync(w));
        string dueDate = $"{Diagnosis}/students/{w.Student}/re-diagnosis-due-date";
        await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Put, dueDate, new { dueOn = InDays(30) }, null));
        Guid referral = Id(await SendReferralAsync(rami, w.Student));
        await DrainOutboxAsync();
        int given = (await ToldAsync(w.Mohamed, "diagnosis.section_to_fill")).Length;

        JsonElement accepted = await ReadAsync(TryAcceptAsync(w.Huda, referral));

        Assert.Equal("Accepted", Text(accepted, "state"));
        JsonElement started = await GetAsync(w.Huda, DiagnosisUrl(accepted.GetProperty("educationalDiagnosisId").GetGuid()));
        Assert.Equal(("ReDiagnosis", "InProgress", referral, w.Diagnosis),
            (Text(started, "purpose"), Text(started, "state"), started.GetProperty("referralId").GetGuid(), started.GetProperty("previousDiagnosisId").GetGuid()));
        Assert.Equal(await HudaIdAsync(), Id(started.GetProperty("startedBy")));
        JsonElement section = await SectionOfAsync(w.Mohamed, started, w.Entries.Speech);
        Assert.Equal(("Open", w.MohamedId), (Text(section, "state"), Id(section.GetProperty("assignee"))));
        Assert.Equal(["Entry EYE", "Entry NAME", "Entry WORDS"], ItemsOf(section).Select(i => Text(i, "nameEn")).Order(StringComparer.Ordinal));
        Assert.All(ItemsOf(section), i => Assert.All(["rating", "value", "answer", "proposal"], p => Assert.True(IsNull(i, p), p)));
        Assert.Equal((6, null, null, true, InDays(0)), EarlierOf(ItemOf(section, w.Entries.Eye)));

        // The one who gets the section and the one who sent the referral are told.
        await DrainOutboxAsync();
        JsonElement[] told = await ToldAsync(w.Mohamed, "diagnosis.section_to_fill");
        Assert.Equal(given + 1, told.Length);
        Assert.Contains(told, n => Text(n, "link") == $"/diagnosis/sections/{Id(section)}");
        Assert.Equal($"/diagnosis/referrals/{referral}", Text(Assert.Single(await ToldAsync(rami, "diagnosis.referral_accepted")), "link"));

        // The due date goes with the start, and comes back with the cancelling.
        Assert.True(IsNull((await PageAsync(w.Huda, w.Student)).GetProperty("reDiagnosis"), "dueOn"));
        await ReadAsync(TryCancelAsync(w.Huda, Id(started)));
        Assert.Equal(InDays(30), Text((await PageAsync(w.Huda, w.Student)).GetProperty("reDiagnosis"), "dueOn"));
    }

    [Fact]
    public async Task AReferral_TellsThatAcceptingItStartsAReDiagnosis_OnlyWhileItWaits_AndOnlyToAReaderOfTheDiagnosis()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await JoinCareTeamAsync(w.World, ApiFactory.Mohamed);
        Guid referral = Id(await SendReferralAsync(rami, w.Student));
        await AssertStartsAsync(w.Huda, false);
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);

        await AssertStartsAsync(w.Huda, true);
        await AssertStartsAsync(w.Mohamed, true);

        // The sender is not on the care team, and does not learn that there is a diagnosis.
        await AssertStartsAsync(rami, false);
        Assert.False(Is(Assert.Single(await ItemsAsync(rami, $"{Diagnosis}/referrals/mine")), "startsReDiagnosis"));

        // Not of a student without an approved one, nor once it is decided.
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000045");
        Assert.False(Is(await SendReferralAsync(w.Huda, other), "startsReDiagnosis"));
        Assert.Equal([(other, false), (w.Student, true)],
            (await ItemsAsync(w.Huda, $"{Diagnosis}/referrals?state=Submitted")).Select(r => (Id(r.GetProperty("student")), Is(r, "startsReDiagnosis"))));
        Assert.False(Is(await ReadAsync(TryAcceptAsync(w.Huda, referral)), "startsReDiagnosis"));
        await AssertStartsAsync(w.Huda, false);

        async Task AssertStartsAsync(HttpClient client, bool starts) =>
            Assert.Equal(starts, Is(await GetAsync(client, $"{Diagnosis}/referrals/{referral}"), "startsReDiagnosis"));
    }

    [Fact]
    public async Task AcceptingAReferral_TakesTheNewVersionOfTheChosenChecklists_AndWithoutAChoiceKeepsEveryVersion()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid checklist = await CreateChecklistAsync(w, "KEEP", w.Entries.Speech, Item("Points", "First words", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        await ReadAsync(TryAddChecklistAsync(w.Huda, section, checklist));
        await ReadAsync(TrySignAsync(w.Huda, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));
        await DrainOutboxAsync();
        await SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{checklist}",
            Checklist("KEEP", w.Entries.Speech, [Item("Nods", "Gestures", w.Entries.SkillArea)], "Second edition"), HttpStatusCode.OK);

        foreach (string? body in new[] { null, "{}", "null", """{"useNewVersionOf":null}""", """{"useNewVersionOf":[]}""" })
        {
            JsonElement kept = await AcceptedAsync(TryAcceptAsync(w.Huda, Id(await SendReferralAsync(w.Huda, w.Student)), body));
            Assert.Equal([(checklist, 1)], VersionsOf(await SectionOfAsync(w.Huda, kept, w.Entries.Speech)));
            await ReadAsync(TryCancelAsync(w.Huda, Id(kept)));
        }

        Guid referral = Id(await SendReferralAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotUsed, TryAcceptAsync(w.Huda, referral, $$"""{"useNewVersionOf":["{{checklist}}","{{Guid.CreateVersion7()}}"]}"""));
        Assert.Equal("Submitted", Text(await GetAsync(w.Huda, $"{Diagnosis}/referrals/{referral}"), "state"));

        JsonElement renewed = await AcceptedAsync(TryAcceptAsync(w.Huda, referral, $$"""{"useNewVersionOf":["{{checklist}}"]}"""));

        section = await SectionOfAsync(w.Huda, renewed, w.Entries.Speech);
        Assert.Equal([(checklist, 2)], VersionsOf(section));
        Assert.Contains("Nods", ItemsOf(section).Select(i => Text(i, "nameEn")));

        async Task<JsonElement> AcceptedAsync(Task<HttpResponseMessage> request) =>
            await GetAsync(w.Huda, DiagnosisUrl((await ReadAsync(request)).GetProperty("educationalDiagnosisId").GetGuid()));
    }

    [Fact]
    public async Task AReferralOfAStudentWithOnlyACancelledDiagnosis_StartsAFirstDiagnosis_AndHasNoChecklistToRenew()
    {
        using SectionWorld w = await SectionWorldAsync();
        await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech);
        await ReadAsync(TryCancelAsync(w.Huda, w.Diagnosis));
        Guid referral = Id(await SendReferralAsync(w.Huda, w.Student));
        Assert.False(Is(await GetAsync(w.Huda, $"{Diagnosis}/referrals/{referral}"), "startsReDiagnosis"));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotUsed, TryAcceptAsync(w.Huda, referral, $$"""{"useNewVersionOf":["{{Guid.CreateVersion7()}}"]}"""));

        JsonElement accepted = await ReadAsync(TryAcceptAsync(w.Huda, referral, "{}"));

        JsonElement started = await GetAsync(w.Huda, DiagnosisUrl(accepted.GetProperty("educationalDiagnosisId").GetGuid()));
        Assert.Equal(("FirstDiagnosis", referral), (Text(started, "purpose"), started.GetProperty("referralId").GetGuid()));
        Assert.True(IsNull(started, "previousDiagnosisId"));
        Assert.Empty(SectionsOf(started));
    }

    private const string NotUsed = "diagnosis.educational_diagnoses.checklist_not_used";

    private static Task<JsonElement> SendReferralAsync(HttpClient sender, Guid student) =>
        SendAsync(sender, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = student, report = "لا يتابع الدرس." }, HttpStatusCode.Created);

    /// <param name="body">As it is sent; null for none.</param>
    private static async Task<HttpResponseMessage> TryAcceptAsync(HttpClient client, Guid referral, string? body = null)
    {
        using StringContent? content = body is null ? null : new(body, System.Text.Encoding.UTF8, "application/json");
        return await client.PostAsync(TestApi.Url($"{Diagnosis}/referrals/{referral}/accept"), content);
    }

    private static (Guid Checklist, int Version)[] VersionsOf(JsonElement section) =>
        [.. section.GetProperty("checklists").EnumerateArray().Select(c => (c.GetProperty("checklistId").GetGuid(), c.GetProperty("versionNumber").GetInt32()))];

    private static (int? Rating, decimal? Value, string? Answer, bool IsWeakPoint, string? Date) EarlierOf(JsonElement item)
    {
        JsonElement earlier = item.GetProperty("earlier");
        return (IsNull(earlier, "rating") ? null : earlier.GetProperty("rating").GetInt32(), IsNull(earlier, "value") ? null : earlier.GetProperty("value").GetDecimal(),
            Text(earlier, "answer"), Is(earlier, "isWeakPoint"), Text(earlier, "date"));
    }
}
