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
        await DeliverAsync();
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
        await DeliverAsync();
        await SaveChecklistAsync("Third edition", Item("Jumps", "Gestures", w.Entries.SkillArea));
        section = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal([(checklist, 2), (unchanged, 1)], VersionsOf(section));
        Assert.Equal(items, section.GetProperty("items").GetRawText());

        Task SaveChecklistAsync(string name, params CheckItem[] content) =>
            SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{checklist}", Checklist("KEEP", w.Entries.Speech, content, name), HttpStatusCode.OK);
    }

    [Fact]
    public async Task AnItemOfTwoChecklists_StaysOnTheOneThatKeepsItsVersion_WhenOnlyTheOtherIsRenewed()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid kept = await CreateChecklistAsync(w, "KEEP", w.Entries.Speech, Item("Points", "Words", w.Entries.SkillArea), Item("Waves", "Words", w.Entries.SkillArea));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, kept));
        Guid points = ItemNamed(section, "Points").GetProperty("skillItemId").GetGuid();
        Guid renewed = await CreateChecklistAsync(w, "RENEW", w.Entries.Speech,
            Item("Claps", "Gestures", w.Entries.SkillArea), Item("Points", "Gestures", w.Entries.SkillArea) with { Id = points });
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, renewed));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(Id(ItemNamed(section, "Points")), "Yes")]));
        await ReadAsync(TrySignAsync(w.Mohamed, Id(section)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [])));
        await DrainOutboxAsync();
        await SendAsync(w.Layla, HttpMethod.Put, $"{Checklists}/{renewed}",
            Checklist("RENEW", w.Entries.Speech, [Item("Nods", "Gestures", w.Entries.SkillArea)], "Second edition"), HttpStatusCode.OK);

        section = await SectionOfAsync(w.Huda, await StartAgainAsync(w.Huda, w.Student, renewed), w.Entries.Speech);

        Assert.Equal([(kept, 1), (renewed, 2)], VersionsOf(section));
        Assert.Equal([("Points", kept), ("Waves", kept), ("Nods", renewed)],
            ItemsOf(section)[3..].Select(i => (Text(i, "nameEn")!, i.GetProperty("checklistId").GetGuid())));
        Assert.Equal("Yes", EarlierOf(ItemNamed(section, "Points")).Answer);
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
        await DeliverAsync();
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

    private static (Guid Checklist, int Version)[] VersionsOf(JsonElement section) =>
        [.. section.GetProperty("checklists").EnumerateArray().Select(c => (c.GetProperty("checklistId").GetGuid(), c.GetProperty("versionNumber").GetInt32()))];

    private static (int? Rating, decimal? Value, string? Answer, bool IsWeakPoint, string? Date) EarlierOf(JsonElement item)
    {
        JsonElement earlier = item.GetProperty("earlier");
        return (IsNull(earlier, "rating") ? null : earlier.GetProperty("rating").GetInt32(), IsNull(earlier, "value") ? null : earlier.GetProperty("value").GetDecimal(),
            Text(earlier, "answer"), Is(earlier, "isWeakPoint"), Text(earlier, "date"));
    }
}
