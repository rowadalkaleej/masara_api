using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 75: a Supervisor reviews a Submitted diagnosis, confirms the decisions and approves it with its
/// result. After that nothing in it changes.</summary>
public sealed class ApprovalTests(ApiFactory factory) : ApprovalTestBase(factory)
{
    [Fact]
    public async Task ASupervisor_ApprovesASubmittedDiagnosis_WithItsResult()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        JsonElement before = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.True(Is(before, "canApprove"));
        Assert.True(IsNull(before, "result"));

        HttpResponseMessage response = await TryApproveAsync(w.Huda, w.Diagnosis,
            Approval(w.World.Catalog.Developmental, s.Decisions, "Eligible", "Moderate", " جلستان في الأسبوع. "), Version(before));

        JsonElement approved = await ReadAsync(Task.FromResult(response));
        Assert.Equal(("Approved", false, false), (Text(approved, "state"), Is(approved, "canEdit"), Is(approved, "canApprove")));
        Assert.Equal($"\"{Version(approved)}\"", response.Headers.ETag!.Tag);
        JsonElement result = approved.GetProperty("result");
        Assert.Equal((w.World.Catalog.Developmental, "DEV", "Developmental disorders"),
            (Id(result.GetProperty("category")), Text(result.GetProperty("category"), "code"), Text(result.GetProperty("category"), "nameEn")));
        Assert.Equal(("Moderate", "جلستان في الأسبوع.", "Eligible"), (Text(result, "degree"), Text(result, "recommendations"), Text(result, "outcome")));
        Assert.True(IsNull(result, "reviewDate"));
        Assert.Equal(await HudaIdAsync(), Id(result.GetProperty("approvedBy")));
        AssertNow(result, "approvedAt");

        // It is history from now on, and every reader finds the result in it.
        JsonElement read = await GetAsync(w.Mohamed, DiagnosisUrl(w.Diagnosis));
        Assert.Equal(("Approved", "Moderate"), (Text(read, "state"), Text(read.GetProperty("result"), "degree")));
        Assert.Equal("Approved", Text(Assert.Single(await ListAsync(w.Huda, $"{Diagnosis}/students/{w.Student}/educational-diagnoses")), "state"));
    }

    [Fact]
    public async Task TheReview_ShowsEveryProposedDecisionOfEverySection_ByPriority_ThenTheWeakPointsWithoutOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement psychology = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);
        Guid focus = Id(ItemOf(psychology, w.Entries.Focus));
        await ReadAsync(TrySaveAsync(w.Huda, Id(psychology), [Answer(focus, rating: 7)]));
        await ReadAsync(TryOutsideReportAsync(w.Huda, Id(psychology), "مركز النور", Pdf));
        await ReadAsync(TrySignAsync(w.Huda, Id(psychology)));
        Submitted s = await SubmitAsync(w);

        HttpResponseMessage response = await TryReviewAsync(w.Huda, w.Diagnosis);

        JsonElement review = await ReadAsync(Task.FromResult(response));
        uint version = Version(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)));
        Assert.Equal((w.Diagnosis, version, 7), (Id(review), Version(review), review.GetProperty("weakPointLine").GetInt32()));
        Assert.Equal($"\"{version}\"", response.Headers.ETag!.Tag);
        Assert.Equal(w.Student, Id(review.GetProperty("student")));
        Assert.Equal([w.World.Catalog.Developmental], review.GetProperty("medicalCategories").EnumerateArray().Select(Id));
        JsonElement[] sections = SectionsOf(review);
        Assert.Equal([("PSYCH", true), ("SPEECH", false)], sections.Select(x => (Text(x.GetProperty("discipline"), "code")!, Is(x, "isFromOutsideReport"))));
        Assert.Equal([await HudaIdAsync(), w.MohamedId], sections.Select(x => Id(x.GetProperty("signedBy"))));
        Assert.All(sections, x => AssertNow(x, "signedAt"));
        Assert.Equal((s.Section, "يحب الموسيقى.", "جلسات نطق."), (sections[1].GetProperty("sectionId").GetGuid(), Text(sections[1], "strengths"), Text(sections[1], "needs")));

        // A strength nobody proposed anything for is not in it.
        Assert.Empty(ItemsOf(sections[0]));
        JsonElement[] items = ItemsOf(sections[1]);
        Assert.Equal([("Entry NAME", "AddToIep", 1), ("Entry EYE", "Monitor", 2), ("Entry WORDS", "NoAction", 3)], items.Select(ProposalOf));
        Assert.Equal([("يبدأ باسمه.", false), ("SECRET-PROPOSAL", true), (null, false)],
            items.Select(i => (Text(i.GetProperty("proposal"), "note"), Is(i.GetProperty("proposal"), "isNoteInternal"))));
        Assert.All(items, i => Assert.Equal((true, w.MohamedId, "TALK"),
            (Is(i, "isWeakPoint"), Id(i.GetProperty("proposal").GetProperty("proposedBy")), Text(i.GetProperty("skillArea"), "code"))));
        Assert.Equal([(s.Name, "YesNo"), (s.Eye, "Rating"), (s.Words, "Quantity")], items.Select(i => (i.GetProperty("itemId").GetGuid(), Text(i, "type")!)));
        Assert.Equal(("No", 6), (Text(items[0], "answer"), items[1].GetProperty("rating").GetInt32()));
        Assert.Equal((19m, 20m, "HigherIsBetter", "words"), (items[2].GetProperty("value").GetDecimal(), items[2].GetProperty("target").GetDecimal(),
            Text(items[2], "direction"), Text(items[2].GetProperty("unit"), "en")));

        // The line is raised after the signatures: FOCUS is a weak point now, and nobody proposed anything for it.
        await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, 8));
        review = await ReviewAsync(w.Huda, w.Diagnosis);
        Assert.Equal(8, review.GetProperty("weakPointLine").GetInt32());
        JsonElement late = Assert.Single(ItemsOf(SectionsOf(review)[0]));
        Assert.Equal((focus, true, true), (late.GetProperty("itemId").GetGuid(), Is(late, "isWeakPoint"), IsNull(late, "proposal")));

        // Below it EYE is one no longer, and its proposal stays.
        await ReadAsync(TrySetLineAsync(w.Huda, w.Diagnosis, 5));
        review = await ReviewAsync(w.Huda, w.Diagnosis);
        Assert.Equal([("Entry NAME", true), ("Entry EYE", false), ("Entry WORDS", true)],
            ItemsOf(SectionsOf(review)[1]).Select(i => (Text(i, "nameEn")!, Is(i, "isWeakPoint"))));
    }

    [Fact]
    public async Task TheSupervisor_ConfirmsOrChangesEachDecision_AndEachShowsWhoProposedAndWhoConfirmedIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        Assert.All(ItemsOf(await GetAsync(w.Huda, SectionUrl(s.Section))), i => Assert.True(IsNull(i, "decision")));

        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental,
        [
            Propose(s.Eye, "AddToIep", 1, " أهم من الاسم. "), Propose(s.Name, "AddToIep", 2, "للمدرسة فقط.", isNoteInternal: true), Propose(s.Words, "NoAction"),
        ])));

        JsonElement section = await GetAsync(w.Mohamed, SectionUrl(s.Section));
        Assert.Equal([("Entry EYE", "Monitor", 2), ("Entry NAME", "AddToIep", 1), ("Entry WORDS", "NoAction", 3)],
            ItemsOf(section).Select(ProposalOf).OrderBy(p => p.Item, StringComparer.Ordinal));
        JsonElement[] decisions = [.. ItemsOf(section).OrderBy(i => Text(i, "nameEn"), StringComparer.Ordinal).Select(i => i.GetProperty("decision"))];
        Assert.Equal([("AddToIep", 1, "أهم من الاسم.", false), ("AddToIep", 2, "للمدرسة فقط.", true), ("NoAction", (int?)null, null, false)],
            decisions.Select(d => (Text(d, "decision")!, PriorityOf(d), Text(d, "note"), Is(d, "isNoteInternal"))));
        Guid huda = await HudaIdAsync();
        Assert.All(decisions, d =>
        {
            Assert.Equal(huda, Id(d.GetProperty("confirmedBy")));
            AssertNow(d, "confirmedAt");
        });
        Assert.All(ItemsOf(section), i => Assert.Equal(w.MohamedId, Id(i.GetProperty("proposal").GetProperty("proposedBy"))));
    }

    [Fact]
    public async Task AStrength_IsAddedToTheIepWithOrWithoutAPriority_OrNothingIsDone_AndIsNeverMonitored()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(section, w.Entries.Eye)), Id(ItemOf(section, w.Entries.Words)), Id(ItemOf(section, w.Entries.Name)));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [Answer(eye, rating: 9), Answer(words, value: 25), YesNo(name, "Yes")]));
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(eye, "AddToIep", 5), Propose(words, "AddToIep")]));

        // By priority, then the one without.
        Assert.Equal([("Entry EYE", "AddToIep", 5), ("Entry WORDS", "AddToIep", null)], ItemsOf(Assert.Single(SectionsOf(await ReviewAsync(w.Huda, w.Diagnosis)))).Select(ProposalOf));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAllowed,
            TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [Propose(eye, "Monitor", 1), Propose(words, "AddToIep")])));

        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [Propose(eye, "NoAction"), Propose(words, "AddToIep")])));

        section = await GetAsync(w.Huda, SectionUrl(Id(section)));
        Assert.Equal(("NoAction", null), (Text(ItemOf(section, w.Entries.Eye).GetProperty("decision"), "decision"), PriorityOf(ItemOf(section, w.Entries.Eye).GetProperty("decision"))));
        Assert.Equal(("AddToIep", null), (Text(ItemOf(section, w.Entries.Words).GetProperty("decision"), "decision"), PriorityOf(ItemOf(section, w.Entries.Words).GetProperty("decision"))));
        Assert.True(IsNull(ItemOf(section, w.Entries.Name), "decision"));
    }

    [Fact]
    public async Task AnItemAboveTheAge_AfterTheBirthDateIsCorrected_IsNoWeakPointAndNoStrength_SoNothingIsDoneAboutIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid checklist = await CreateChecklistAsync(w, "AGES", w.Entries.Speech,
            Item("Asks", "Talks", w.Entries.SkillArea, 40), Item("Waits", "Talks", w.Entries.SkillArea, 40));
        JsonElement section = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        section = await ReadAsync(TryAddChecklistAsync(w.Mohamed, section, checklist));
        (Guid asks, Guid waits) = (Id(ItemNamed(section, "Asks")), Id(ItemNamed(section, "Waits")));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), [YesNo(asks, "No"), YesNo(waits, "Yes")]));
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(section), [Propose(asks, "AddToIep", 1), Propose(waits, "AddToIep", 2)]));
        Assert.Equal([("Asks", true, false), ("Waits", false, true)], await SidesAsync());

        // Three months old, and both items are for children of 40 months.
        await Factory.ExecuteAsync("update students.students set \"DateOfBirth\" = current_date - 90 where \"Id\" = @id", ("id", w.Student));

        Assert.Equal([("Asks", false, false), ("Waits", false, false)], await SidesAsync());
        foreach (object[] decisions in new object[][]
        {
            [Propose(asks, "AddToIep", 1), Propose(waits, "NoAction")], [Propose(asks, "NoAction"), Propose(waits, "AddToIep", 1)],
            [Propose(asks, "Monitor", 1), Propose(waits, "NoAction")],
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, NotAllowed, TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, decisions)));
        }

        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, [Propose(asks, "NoAction"), Propose(waits, "NoAction")])));

        async Task<(string, bool, bool)[]> SidesAsync() =>
            [.. ItemsOf(Assert.Single(SectionsOf(await ReviewAsync(w.Huda, w.Diagnosis)))).Select(i => (Text(i, "nameEn")!, Is(i, "isWeakPoint"), Is(i, "isStrength")))];
    }

    [Fact]
    public async Task AnApproval_WithoutItsCategoryItsOutcomeOrItsDecisions_IsRefused_AndStoresNothing()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        Guid category = w.World.Catalog.Developmental;
        Guid retired = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/medical-categories", new { code = "OLD", nameAr = "قديم", nameEn = "Old" }, HttpStatusCode.Created));
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/medical-categories/{retired}/deactivate", null, HttpStatusCode.OK);
        (object name, object eye, object words) = (s.Decisions[0], s.Decisions[1], s.Decisions[2]);

        foreach ((string code, object body) in new (string, object)[]
        {
            ("category_required", Approval(null, s.Decisions)),
            ("category_not_offered", Approval(Guid.CreateVersion7(), s.Decisions)),
            ("category_not_offered", Approval(w.World.Catalog.Autism, s.Decisions)),
            ("category_not_offered", Approval(retired, s.Decisions)),
            ("outcome_required", Approval(category, s.Decisions, outcome: null)),
            ("decisions_incomplete", Approval(category, [])),
            ("decisions_incomplete", Approval(category, [name, eye])),
            ("decisions_incomplete", Approval(category, [name, eye, eye])),
            ("decisions_incomplete", Approval(category, [name, eye, words, eye])),
            ("decisions_incomplete", Approval(category, [name, eye, words, Propose(Guid.CreateVersion7(), "NoAction")])),
            ("priority_required", Approval(category, [name, Propose(s.Eye, "Monitor"), words])),
            ("priority_required", Approval(category, [Propose(s.Name, "AddToIep"), eye, words])),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, $"diagnosis.educational_diagnoses.{code}", TryApproveAsync(w.Huda, w.Diagnosis, body));
        }

        // The form is wrong, and the answer names the fields as they were sent.
        await AssertInvalidAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(category,
            [
                Propose(s.Name, "AddToIep", 0), Propose(s.Eye, "Later", 1, new string('م', 2001)), new { itemId = s.Words, decision = "Monitor", priority = 1.5 },
                Propose(s.Words, "Monitor", 1000), null, new { priority = 1 },
            ], "Maybe", "NotStated", new string('ت', 8001))),
            "degree", "outcome", "recommendations", "decisions[0].priority", "decisions[1].decision", "decisions[1].note", "decisions[2].priority",
            "decisions[2].isNoteInternal", "decisions[3].priority", "decisions[4]", "decisions[5].itemId", "decisions[5].decision", "decisions[5].isNoteInternal");
        await AssertInvalidAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(category, null)), "decisions");

        JsonElement still = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.Equal(("Submitted", true, true), (Text(still, "state"), Is(still, "canApprove"), IsNull(still, "result")));
        Assert.All(ItemsOf(await GetAsync(w.Huda, SectionUrl(s.Section))), i => Assert.True(IsNull(i, "decision")));

        // The longest texts and the last priority are taken.
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(category,
            [Propose(s.Name, "AddToIep", 999, new string('م', 2000)), eye, words], "NotEligible", "Profound", new string('ت', 8000))));
    }

    [Fact]
    public async Task OnlyUnderObservation_TakesAReviewDate_FromTodayOn_AndNeedsNone()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        Guid category = w.World.Catalog.Developmental;
        foreach (string outcome in new[] { "Eligible", "NotEligible" })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.educational_diagnoses.review_date_not_allowed",
                TryApproveAsync(w.Huda, w.Diagnosis, Approval(category, s.Decisions, outcome, reviewDate: InDays(5))));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.educational_diagnoses.review_date_in_past",
            TryApproveAsync(w.Huda, w.Diagnosis, Approval(category, s.Decisions, "UnderObservation", reviewDate: InDays(-1))));

        string today = InDays(0);
        JsonElement approved = await ApproveAsync(s, "UnderObservation", today);
        Assert.Equal(("UnderObservation", today), (Text(approved.GetProperty("result"), "outcome"), Text(approved.GetProperty("result"), "reviewDate")));

        Guid next = await StartAsync(w.Huda, w.Student);
        await ApproveAgainAsync(w.Huda, next, category, "UnderObservation");
        JsonElement without = (await GetAsync(w.Huda, DiagnosisUrl(next))).GetProperty("result");
        Assert.Equal(("UnderObservation", true, true), (Text(without, "outcome"), IsNull(without, "reviewDate"), IsNull(without, "degree")));
    }

    [Fact]
    public async Task ADiagnosis_InProgress_CancelledOrApproved_IsNeitherReviewedNorApproved()
    {
        using SectionWorld w = await SectionWorldAsync();
        async Task RefusedAsync(Guid diagnosis)
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotSubmitted, TryReviewAsync(w.Huda, diagnosis));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotSubmitted, TryApproveAsync(w.Huda, diagnosis, Approval(w.World.Catalog.Developmental, [])));
            Assert.False(Is(await GetAsync(w.Huda, DiagnosisUrl(diagnosis)), "canApprove"));
        }

        await RefusedAsync(w.Diagnosis);

        // One of its two sections is signed.
        Guid psychology = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology));
        Guid speech = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech));
        await ReadAsync(TrySignAsync(w.Huda, psychology));
        await RefusedAsync(w.Diagnosis);

        await ReadAsync(TrySignAsync(w.Huda, speech));
        Assert.Equal("Approved", Text(await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, []))), "state"));
        await RefusedAsync(w.Diagnosis);

        Guid cancelled = await StartAsync(w.Huda, w.Student);
        await ReadAsync(TryCancelAsync(w.Huda, cancelled));
        await RefusedAsync(cancelled);
    }

    [Fact]
    public async Task OnlyASupervisorOfTheStudent_ReviewsAndApproves_WhoeverAcceptedTheReferral()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        object body = Approval(w.World.Catalog.Developmental, s.Decisions);
        using HttpClient manager = await StaffAsync(w.Ahmed, "sara", BranchManager, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);

        // Mohamed is on the care team and signed the section.
        foreach (HttpClient reader in new[] { manager, coordinator, w.Mohamed, w.Ahmed })
        {
            Assert.False(Is(await GetAsync(reader, DiagnosisUrl(w.Diagnosis)), "canApprove"));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, DiagnosisSupervisorOnly, TryReviewAsync(reader, w.Diagnosis));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, DiagnosisSupervisorOnly, TryApproveAsync(reader, w.Diagnosis, body));
        }

        // Omar supervises another branch, Noura teaches the student's group, and the last one is the student's guardian.
        SchoolWorld school = await SchoolWorld.CreateAsync(w.Ahmed, Riyadh, Jeddah);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/education/branches/{Riyadh}/assignments",
            new { userId = school.Noura, academicYearId = school.Year, kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA, role = "Lead" }, HttpStatusCode.Created);
        using HttpClient noura = await school.NouraAsync(Factory, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        foreach (HttpClient outsider in new[] { w.Omar, noura, guardian })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, TryReviewAsync(outsider, w.Diagnosis));
            await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, TryApproveAsync(outsider, w.Diagnosis, body));
        }

        // Huda accepted the referral.
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement approved = await ReadAsync(TryApproveAsync(reem, w.Diagnosis, body));
        Assert.Equal(await Factory.UserIdAsync("reem@masara.test"), Id(approved.GetProperty("result").GetProperty("approvedBy")));
    }

    [Fact]
    public async Task TheHeadSupervisor_ApprovesInAnyBranch()
    {
        using SectionWorld w = await SectionWorldAsync();
        await SubmitAsync(w);
        Guid inJeddah = await StartAsync(w.Omar, await RegisterAsync(w.Ahmed, Jeddah, "1800000031"));
        Guid section = Id(await PickAsync(w.Omar, inJeddah, w.Entries.Psychology));
        await ReadAsync(TrySignAsync(w.Omar, section));

        JsonElement approved = await ReadAsync(TryApproveAsync(w.Layla, inJeddah, Approval(w.World.Catalog.Sensory, [])));

        Assert.Equal(("Approved", await Factory.UserIdAsync("layla@masara.test")), (Text(approved, "state"), Id(approved.GetProperty("result").GetProperty("approvedBy"))));
        Assert.Equal(3, SectionsOf(await ReviewAsync(w.Layla, w.Diagnosis)).Sum(x => ItemsOf(x).Length));
    }

    [Fact]
    public async Task WithoutAConsentAReportOrAMedicalDiagnosis_ADiagnosisIsStillApproved()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        Assert.Equal("Missing", Text(Assert.Single(Records(await PageAsync(w.Huda, w.Student))), "report"));
        JsonElement approved = await ApproveAsync(s);
        Assert.Equal(("Approved", true), (Text(approved, "state"), IsNull(approved, "consent")));

        Guid without = await RegisterAsync(w.Ahmed, Riyadh, "1800000032");
        Guid diagnosis = await StartAsync(w.Huda, without);
        await ApproveEmptyAsync(w, diagnosis, w.World.Catalog.Sensory);
        Assert.Empty(Records(await PageAsync(w.Huda, without)));
        Assert.Equal("Approved", Text(await GetAsync(w.Huda, DiagnosisUrl(diagnosis)), "state"));
    }

    [Fact]
    public async Task NothingOfAnApprovedDiagnosis_Changes()
    {
        using SectionWorld w = await SectionWorldAsync();
        await GrantItemsEditAsync(w.Ahmed, w.MohamedId, Riyadh);
        Guid checklist = await CreateChecklistAsync(w, "CHECK", w.Entries.Speech, Item("Waits", "Play", w.Entries.SkillArea));
        Submitted s = await SubmitAsync(w);
        await ApproveAsync(s, degree: "Mild");
        JsonElement approved = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        JsonElement section = await GetAsync(w.Huda, SectionUrl(s.Section));

        foreach (Task<HttpResponseMessage> refused in new[]
        {
            TryPickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology, null), TryAssignAsync(w.Huda, s.Section, null),
            TrySaveAsync(w.Mohamed, s.Section, [Answer(s.Eye, rating: 10)]), TrySaveAsync(w.Huda, s.Section), TryAddItemsAsync(w.Mohamed, s.Section, w.Entries.Eye),
            TryRemoveItemAsync(w.Mohamed, s.Section, s.Eye), TryAddChecklistAsync(w.Mohamed, section, checklist),
            TryOutsideReportAsync(w.Huda, s.Section, "مركز النور", Pdf), TrySignWithAsync(w.Mohamed, s.Section, s.Decisions), TryReturnAsync(w.Huda, s.Section),
            TrySetLineAsync(w.Huda, w.Diagnosis, 5), TryCancelAsync(w.Huda, w.Diagnosis), TryConsentAsync(w.Huda, w.Diagnosis),
            SendVersionedAsync(w.Huda, HttpMethod.Put, $"{DiagnosisUrl(w.Diagnosis)}/tell-guardian", new { tellGuardian = true }, null),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpen, refused);
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, NotSubmitted,
            TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Sensory, s.Decisions, "NotEligible")));

        // Nor does it change with the member leaving the care team, or with the birth date the age was counted from.
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await Factory.ExecuteAsync("update students.students set \"DateOfBirth\" = current_date - 90 where \"Id\" = @id", ("id", w.Student));
        JsonElement diagnosisNow = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        JsonElement sectionNow = await GetAsync(w.Huda, SectionUrl(s.Section));
        Assert.Equal(approved.GetRawText(), diagnosisNow.GetRawText());
        Assert.Equal(section.GetRawText(), sectionNow.GetRawText());
        Assert.All(["canFill", "canEditItems", "canReturn", "canAssign", "canCompleteFromOutsideReport"], p => Assert.False(Is(sectionNow, p), p));

        // And the student can be given a new one.
        Assert.NotEqual(w.Diagnosis, await StartAsync(w.Huda, w.Student));
    }

    [Fact]
    public async Task TwoSupervisorsApprovingAtOnce_OneWins_AndTheOtherIsToldOfTheConflict()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        uint version = Version(await ReviewAsync(w.Huda, w.Diagnosis));

        HttpResponseMessage[] answers = await SendTogetherAsync(w.Diagnosis,
            () => TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, s.Decisions), version),
            () => TryApproveAsync(w.Layla, w.Diagnosis, Approval(w.World.Catalog.Sensory, s.Decisions, "NotEligible"), version));

        HttpResponseMessage won = Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(Assert.Single(answers, a => a != won)));
        Assert.Equal(ResultOf(await won.ReadAsync<JsonElement>()), ResultOf(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis))));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%EducationalDiagnosisApproved%'"));
    }

    [Fact]
    public async Task OnlyTheVersionThatWasReviewed_IsApproved()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        object body = Approval(w.World.Catalog.Developmental, s.Decisions);
        uint reviewed = Version(await ReviewAsync(w.Huda, w.Diagnosis));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, SendVersionedAsync(w.Huda, HttpMethod.Post, $"{DiagnosisUrl(w.Diagnosis)}/approve", body, null));

        // The section is returned meanwhile, and then signed again with other proposals.
        await ReadAsync(TryReturnAsync(w.Layla, s.Section));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveAsync(w.Huda, w.Diagnosis, body, reviewed));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotSubmitted, TryApproveAsync(w.Huda, w.Diagnosis, body));
        await ReadAsync(TrySignWithAsync(w.Mohamed, s.Section, [Propose(s.Eye, "AddToIep", 1), Propose(s.Words, "AddToIep", 2), Propose(s.Name, "AddToIep", 3)]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveAsync(w.Huda, w.Diagnosis, body, reviewed));

        // A change of the line is another review too.
        reviewed = Version(await ReviewAsync(w.Huda, w.Diagnosis));
        await ReadAsync(TrySetLineAsync(w.Layla, w.Diagnosis, 8));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveAsync(w.Huda, w.Diagnosis, body, reviewed));

        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, body));
    }

    [Fact]
    public async Task AReturnSentAtTheSameMoment_AndTheApproval_NeverBothSucceed()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        uint version = Version(await ReviewAsync(w.Huda, w.Diagnosis));

        HttpResponseMessage[] answers = await SendTogetherAsync(w.Diagnosis,
            () => TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, s.Decisions), version),
            () => TryReturnAsync(w.Layla, s.Section));

        bool approved = answers[0].StatusCode == HttpStatusCode.OK;
        await AssertRefusedAsync(HttpStatusCode.Conflict, approved ? NotOpen : Conflict, Task.FromResult(answers[approved ? 1 : 0]));
        Assert.Equal(HttpStatusCode.OK, answers[approved ? 0 : 1].StatusCode);
        Assert.Equal((approved ? "Approved" : "InProgress", approved ? "Signed" : "Returned"),
            (Text(await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis)), "state"), Text(await GetAsync(w.Huda, SectionUrl(s.Section)), "state")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACancellationOrAPickedSectionAtTheSameMoment_AndTheApproval_NeverBothSucceed(bool cancels)
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        uint version = Version(await ReviewAsync(w.Huda, w.Diagnosis));

        HttpResponseMessage[] answers = await SendTogetherAsync(w.Diagnosis,
            () => TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, s.Decisions), version),
            () => cancels ? TryCancelAsync(w.Layla, w.Diagnosis) : TryPickAsync(w.Layla, w.Diagnosis, w.Entries.Psychology, null));

        bool approved = answers[0].StatusCode == HttpStatusCode.OK;
        await AssertRefusedAsync(HttpStatusCode.Conflict, approved ? NotOpen : Conflict, Task.FromResult(answers[approved ? 1 : 0]));
        Assert.True(answers[approved ? 0 : 1].IsSuccessStatusCode);
        JsonElement now = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.Equal((approved ? "Approved" : cancels ? "Cancelled" : "InProgress", approved || cancels ? 1 : 2), (Text(now, "state"), SectionsOf(now).Length));
    }

    [Fact]
    public async Task ADiagnosis_IsNotApproved_WhenItsDecisionsCannotBeSaved()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);

        await WhileNoRowCanBeAddedAsync("item_decisions", async () => Assert.Equal(HttpStatusCode.InternalServerError,
            (await TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental, s.Decisions))).StatusCode));

        JsonElement still = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));
        Assert.Equal(("Submitted", true), (Text(still, "state"), IsNull(still, "result")));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%EducationalDiagnosisApproved%'"));
        await ApproveAsync(s);
    }

    [Fact]
    public async Task TheLog_TellsWhoApprovedAndWhen_WithoutWhatWasDecidedAndTheResult()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);

        await ReadAsync(TryApproveAsync(w.Layla, w.Diagnosis, Approval(w.World.Catalog.Developmental,
            [Propose(s.Name, "AddToIep", 1, "SECRET-NOTE"), Propose(s.Eye, "Monitor", 2, "SECRET-INTERNAL", isNoteInternal: true), Propose(s.Words, "NoAction")],
            "UnderObservation", "Severe", "SECRET-RECOMMENDATIONS", InDays(30))));

        JsonElement[] entries = await AuditAsync(w.Ahmed, "EducationalDiagnosis", w.Diagnosis);
        JsonElement approval = Assert.Single(entries, e => Text(e, "action") == "Update" && e.GetProperty("newValues").TryGetProperty("ApprovedBy", out _));
        Assert.Equal("layla@masara.test", Text(approval, "userEmail"));
        AssertNow(approval, "timestamp");
        JsonElement values = approval.GetProperty("newValues");
        Guid layla = await Factory.UserIdAsync("layla@masara.test");
        Assert.Equal(layla, values.GetProperty("ApprovedBy").GetGuid());
        AssertNow(values, "ApprovedAt");
        Assert.All(["CategoryId", "CategoryCode", "CategoryNameAr", "CategoryNameEn", "Degree", "Outcome", "Recommendations"],
            p => Assert.Equal("***", Text(values, p)));

        // Only one outcome has a review date, so that there is one would tell it.
        Assert.DoesNotContain("ReviewDate", approval.GetRawText(), StringComparison.Ordinal);

        JsonElement[] decisions = await AuditAsync(w.Ahmed, "ItemDecision");
        Assert.All(decisions, e => Assert.Equal(("Create", "layla@masara.test"), (Text(e, "action"), Text(e, "userEmail"))));
        Assert.All(decisions, e => AssertNow(e, "timestamp"));
        Assert.Equal(new[] { s.Name, s.Eye, s.Words }.Order(), decisions.Select(e => e.GetProperty("newValues").GetProperty("SectionItemId").GetGuid()).Order());
        Assert.All(decisions.Select(e => e.GetProperty("newValues")), v => Assert.Equal((layla, "***", "***", "***"),
            (v.GetProperty("ConfirmedBy").GetGuid(), Text(v, "Decision"), Text(v, "Priority"), Text(v, "Note"))));
        string everything = string.Concat(entries.Concat(decisions).Select(e => e.GetRawText()));
        Assert.All(["SECRET", w.World.Catalog.Developmental.ToString(), "DEV", "Developmental", "Severe", "UnderObservation", InDays(30), "AddToIep", "Monitor", "NoAction"],
            told => Assert.DoesNotContain(told, everything, StringComparison.Ordinal));
    }

    private const string NotAllowed = "diagnosis.educational_diagnoses.decision_not_allowed";

    private static (string? Category, string? Outcome, Guid ApprovedBy) ResultOf(JsonElement diagnosis)
    {
        JsonElement result = diagnosis.GetProperty("result");
        return (Text(result.GetProperty("category"), "code"), Text(result, "outcome"), Id(result.GetProperty("approvedBy")));
    }

    private static int? PriorityOf(JsonElement of) => IsNull(of, "priority") ? null : of.GetProperty("priority").GetInt32();

    private static (string Item, string Decision, int? Priority) ProposalOf(JsonElement item) =>
        (Text(item, "nameEn")!, Text(item.GetProperty("proposal"), "decision")!, PriorityOf(item.GetProperty("proposal")));
}
