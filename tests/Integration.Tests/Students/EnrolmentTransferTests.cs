using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Every new enrolment, by a transfer, a move from a later term or enrolling again, gets the marks and the levels that the student has for its terms. A transfer puts it
/// in the place of each one of the year, running or ended, that starts in its first term or later, and then the year result goes along too. One that started earlier keeps its
/// earlier terms. All values are made up.</summary>
public sealed class EnrolmentTransferTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private const string Sheets = "/api/v1/students/score-sheets";
    private const string Education = "/api/v1/education";

    private HttpClient ahmed = null!;
    private SchoolWorld w = null!;
    private Guid student;
    private Guid enrolment;

    /// <summary>The mark, the level and the year result, up to which step they came: a year result is not submitted, so it stays a draft until it is approved.</summary>
    [Theory]
    [InlineData("Draft", "Draft", "Draft", false)]
    [InlineData("Submitted", "Submitted", "Draft", false)]
    [InlineData("Approved", "Approved", "Approved", false)]
    [InlineData("Published", "Approved", "Approved", true)]
    public async Task EverythingSaved_GoesAlong_InTheStateThatItHad(string upTo, string marks, string result, bool published)
    {
        await ScoredInRiyadhAsync(upTo);
        string before = await SavedAsync();

        JsonElement transferred = await TransferAsync(Jeddah, w.G1, w.GroupJ);

        Assert.Equal(before, await SavedAsync());
        JsonElement year = await YearAsync(ahmed, $"{student}/results");
        Assert.Equal(transferred.GetProperty("id").GetGuid(), year.GetProperty("enrolmentId").GetGuid());
        Assert.Equal((27.5m, marks, published), Mark(year));
        Assert.Equal(("outstanding", marks, published), Level(year));
        JsonElement stored = year.GetProperty("result");
        Assert.Equal((95m, result, published), (stored.GetProperty("conductMark").GetDecimal(), stored.GetProperty("status").GetString(),
            stored.GetProperty("publishedAt").ValueKind != JsonValueKind.Null));
        Assert.Equal(transferred.GetProperty("id").GetGuid(), stored.GetProperty("enrolmentId").GetGuid());
    }

    /// <param name="movedBefore">Out of the group in which it was published, which the transfer covers.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGuardian_StillSeesWhatWasPublished(bool movedBefore)
    {
        await ScoredInRiyadhAsync("Published");
        await FamilyTests.AddGuardianAsync(ahmed, student,
            new { parent = FamilyTests.Father("1000000601", "0505550601", "p601@parents.test"), link = new { relation = "Father", hasAccess = true } });
        using HttpClient parent = await ScoreTests.ParentAsync(Factory, "p601@parents.test", "0505550601");
        if (movedBefore)
        {
            await MoveAsync(w.GroupB, w.T3);
        }

        await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T2);

        JsonElement year = await YearAsync(parent, $"my-children/{student}/results");
        Assert.Equal((27.5m, "Approved", true), Mark(year));
        Assert.Equal(("outstanding", "Approved", true), Level(year));
        Assert.Equal(95m, year.GetProperty("result").GetProperty("conductMark").GetDecimal());
    }

    [Fact]
    public async Task TheNewBranch_GoesOnWithThem_AndTheOldOneReachesThemNoMore()
    {
        await ScoredInRiyadhAsync("Draft");
        Guid now = (await TransferAsync(Jeddah, w.G1, w.GroupJ)).GetProperty("id").GetGuid();
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);
        using HttpClient sara = await SaraAsync();

        JsonElement row = Assert.Single((await SaveMarkAsync(manager, w.GroupJ, now, 29m)).GetProperty("rows").EnumerateArray());
        Assert.Equal((now, 29m), (row.GetProperty("enrolmentId").GetGuid(), row.GetProperty("marks")[0].GetProperty("mark").GetDecimal()));
        uint version = (await YearAsync(manager, $"{student}/results")).GetProperty("result").GetProperty("version").GetUInt32();
        Assert.Equal("Approved", (await SendAsync(manager, HttpMethod.Post, $"{ResultOf(now)}/approve", null, version: version)).GetProperty("status").GetString());

        Assert.Empty((await SheetAsync(sara, w.GroupA)).GetProperty("rows").EnumerateArray());
        Assert.Empty((await SendAsync(sara, HttpMethod.Get, $"{Students}/results/groups/{w.GroupA}")).EnumerateArray());
        await SendAsync(sara, HttpMethod.Get, $"{Students}/{student}/results", expected: HttpStatusCode.NotFound);
        foreach (Guid of in new[] { enrolment, now })
        {
            await SendAsync(sara, HttpMethod.Put, ResultOf(of), new { conductMark = 10 }, HttpStatusCode.NotFound);
        }
    }

    /// <summary>As after a move to another grade in the first term: the marks are in the results with the subject that they were given in.</summary>
    [Fact]
    public async Task InAnotherGrade_TheyStayWithTheirSubjects()
    {
        await ScoredInRiyadhAsync("Approved");
        Guid group = await GroupAsync(Jeddah, "2J", w.G2);
        string before = await SavedAsync();

        await TransferAsync(Jeddah, w.G2, group);

        Assert.Equal(before, await SavedAsync());
        JsonElement year = await YearAsync(ahmed, $"{student}/results");
        Assert.Equal(w.G2, year.GetProperty("gradeId").GetGuid());
        Assert.Equal(new[] { w.G1Math, w.G1Science, w.G2Math }.Order(), year.GetProperty("subjects").EnumerateArray().Select(s => s.GetProperty("gradeSubjectId").GetGuid()).Order());
        Assert.Equal((27.5m, "Approved", false), Mark(year));
        Assert.Equal(("outstanding", "Approved", false), Level(year));
        Assert.Equal(95m, year.GetProperty("result").GetProperty("conductMark").GetDecimal());
    }

    /// <summary>The old enrolment ended and keeps them.</summary>
    [Fact]
    public async Task FromALaterTerm_TheyStayWhereTheyAre()
    {
        await ScoredInRiyadhAsync("Submitted");
        string before = await SavedAsync();

        await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T3);

        Assert.Equal(before, await SavedAsync());
        Assert.Equal([enrolment], await HangOnAsync());
        Assert.Equal((27.5m, "Submitted", false), Mark(await YearAsync(ahmed, $"{student}/results")));
        Assert.Equal(["Enrolled", "Moved"], (await SendAsync(ahmed, HttpMethod.Get, $"{Students}/{student}/enrolments")).EnumerateArray()
            .Select(e => e.GetProperty("status").GetString()!).Order());
    }

    /// <summary>As after a move: nobody is asked for it again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheStudySystem_GoesAlong(bool fromALaterTerm)
    {
        await ScoredInRiyadhAsync("Draft");

        JsonElement transferred = await TransferAsync(Jeddah, w.G1, w.GroupJ, fromALaterTerm ? w.T3 : null);

        Assert.Equal("انتساب", transferred.GetProperty("studySystem").GetString());
    }

    /// <summary>The second one starts before the first term of the enrolment that it replaces.</summary>
    [Fact]
    public async Task TwoTransfers_OneAfterTheOther_LoseNothing()
    {
        await ScoredInRiyadhAsync("Published");
        string before = await SavedAsync();

        await TransferAsync(Jeddah, w.G1, w.GroupJ);
        Guid last = (await TransferAsync(Riyadh, w.G1, w.GroupB, w.T1)).GetProperty("id").GetGuid();

        Assert.Equal(before, await SavedAsync());
        Assert.Equal([last], await HangOnAsync());
        Assert.Equal((27.5m, "Approved", true), Mark(await YearAsync(ahmed, $"{student}/results")));
    }

    /// <summary>The log says that the mark went to another enrolment, and not that somebody deleted it.</summary>
    [Fact]
    public async Task TheLog_HasTheMarkGoToTheNewEnrolment()
    {
        await ScoredInRiyadhAsync("Draft");
        Guid mark = await Factory.ScalarAsync<Guid>("select \"Id\" from students.subject_scores");

        await TransferAsync(Jeddah, w.G1, w.GroupJ);

        Assert.Equal(["Create []", "Update [\"EnrolmentId\"]"], (await SendAsync(ahmed, HttpMethod.Get, $"/api/v1/audit?entity=SubjectScore&entityId={mark}"))
            .GetProperty("items").EnumerateArray().Select(i => $"{i.GetProperty("action").GetString()} {i.GetProperty("changedColumns").GetRawText()}").Order());
    }

    /// <summary>The student changed group in the third term, and is then transferred from the second one. The enrolment in the first group ended, and the new one covers it.</summary>
    [Theory]
    [InlineData("Draft", "Draft", "Draft", false)]
    [InlineData("Submitted", "Submitted", "Draft", false)]
    [InlineData("Approved", "Approved", "Approved", false)]
    [InlineData("Published", "Approved", "Approved", true)]
    public async Task WhatWasSavedBeforeAMove_GoesAlongToo_WhenTheNewEnrolmentCoversIt(string upTo, string marks, string result, bool published)
    {
        await ScoredInRiyadhAsync(upTo);
        await MoveAsync(w.GroupB, w.T3);
        string before = await SavedAsync();

        Guid now = (await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T2)).GetProperty("id").GetGuid();

        Assert.Equal(before, await SavedAsync());
        Assert.Equal([now], await HangOnAsync());
        Assert.Equal(["JED T2- Enrolled"], await EnrolmentsAsync());
        JsonElement year = await YearAsync(ahmed, $"{student}/results");
        Assert.Equal((27.5m, marks, published), Mark(year));
        Assert.Equal(("outstanding", marks, published), Level(year));
        Assert.Equal((95m, result), (year.GetProperty("result").GetProperty("conductMark").GetDecimal(), year.GetProperty("result").GetProperty("status").GetString()));
    }

    [Fact]
    public async Task TheOldBranch_ChangesNothingAnyMore_OnAnEnrolmentThatHadEnded()
    {
        await ScoredInRiyadhAsync("Draft");
        await MoveAsync(w.GroupB, w.T3);
        Guid component = (await SheetAsync(ahmed, w.GroupA)).GetProperty("components")[0].GetProperty("id").GetGuid();
        using HttpClient sara = await SaraAsync();

        await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T2);

        Assert.Empty((await SheetAsync(sara, w.GroupA)).GetProperty("rows").EnumerateArray());
        await SendAsync(sara, HttpMethod.Put, Sheets, new
        {
            groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Math, entries = new[] { new { enrolmentId = enrolment, componentId = component, mark = 5 } },
        }, HttpStatusCode.BadRequest);
        Assert.Equal((27.5m, "Draft", false), Mark(await YearAsync(ahmed, $"{student}/results")));
    }

    /// <summary>In 1A for the first two terms, and transferred from the second one: the enrolment keeps the first term with its mark, and the year result.</summary>
    [Theory]
    [InlineData("Moved")]
    [InlineData("Withdrawn")]
    public async Task AnEnrolmentThatIsCoveredInPart_KeepsTheEarlierTerms(string ended)
    {
        await ScoredInRiyadhAsync("Submitted", fromT1: true);
        await SaveMarkAsync(ahmed, w.GroupA, enrolment, 21m, w.T1);
        if (ended == "Moved")
        {
            await MoveAsync(w.GroupB, w.T3);
        }
        else
        {
            await WithdrawAsync(w.T2);
        }

        string before = await SavedAsync();

        Guid now = (await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T2)).GetProperty("id").GetGuid();

        Assert.Equal(before, await SavedAsync());
        Assert.Equal([$"RUH T1-T1 {ended}", "JED T2- Enrolled"], await EnrolmentsAsync());
        Assert.Equal((21m, enrolment), Assert.Single(await OnSheetAsync(w.GroupA, w.T1)));
        Assert.Equal((27.5m, now), Assert.Single(await OnSheetAsync(w.GroupJ, w.T2)));
        Assert.Empty(await OnSheetAsync(w.GroupA, w.T2));
        Assert.Equal(("outstanding", "Submitted", false), Level(await YearAsync(ahmed, $"{student}/results")));
        Assert.Equal(now, await Factory.ScalarAsync<Guid>("select \"EnrolmentId\" from students.subject_term_levels"));
        Assert.Equal(enrolment, await Factory.ScalarAsync<Guid>("select \"EnrolmentId\" from students.year_results"));
    }

    /// <summary>Data from before: two enrolments with a mark and a level for the same term. Those of the running one count, whichever was made last, and else those of the
    /// one that was made last. The log has the others, as deleted.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task OfTwoMarksForTheSameTerm_ThatOfTheRunningEnrolmentCounts_ElseThatOfTheLastOne(bool runs, bool firstFromT1)
    {
        await ScoredInRiyadhAsync("Draft", firstFromT1);
        Guid second = (await MoveAsync(w.GroupB, w.T3)).GetProperty("id").GetGuid();
        await Factory.ExecuteAsync("update students.enrolments set \"StartTermId\" = @t2 where \"Id\" = @second", ("t2", w.T2), ("second", second));
        await SaveMarkAsync(ahmed, w.GroupB, second, 12m);
        await SaveLevelAsync(w.GroupB, second, "outstanding");
        await Factory.ExecuteAsync("update students.subject_term_levels set \"Status\" = 2 where \"EnrolmentId\" = @second", ("second", second));
        await Factory.ExecuteAsync(runs
            ? "update students.enrolments set \"CreatedAt\" = now() + interval '1 hour' where \"Id\" <> @second"
            : "update students.enrolments set \"Status\" = 3, \"EndTermId\" = \"StartTermId\" where \"Id\" = @second", ("second", second));

        Guid now = (await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T2)).GetProperty("id").GetGuid();

        Assert.Equal((12m, now), Assert.Single(await OnSheetAsync(w.GroupJ, w.T2)));
        JsonElement year = await YearAsync(ahmed, $"{student}/results");
        Assert.Equal((12m, "Draft", false), Mark(year));
        Assert.Equal(("outstanding", "Submitted", false), Level(year));
        Assert.Equal(95m, year.GetProperty("result").GetProperty("conductMark").GetDecimal());
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from students.subject_scores"));
        foreach (string entity in new[] { "SubjectScore", "SubjectTermLevel" })
        {
            Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from shared.audit_logs where entity_name = @entity and action = 3", ("entity", entity)));
        }
    }

    /// <summary>The third term was entered already.</summary>
    [Fact]
    public async Task WhatIsSavedForLaterTerms_GoesAlong_FromTheRunningEnrolmentToo()
    {
        await ScoredInRiyadhAsync("Approved", fromT1: true);
        await SaveMarkAsync(ahmed, w.GroupA, enrolment, 33m, w.T3);

        Guid now = (await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T3)).GetProperty("id").GetGuid();

        Assert.Equal((27.5m, enrolment), Assert.Single(await OnSheetAsync(w.GroupA, w.T2)));
        Assert.Equal((33m, now), Assert.Single(await OnSheetAsync(w.GroupJ, w.T3)));
        Assert.Equal(["RUH T1-T2 Moved", "JED T3- Enrolled"], await EnrolmentsAsync());
    }

    /// <summary>Data from before: two that run in one year.</summary>
    [Fact]
    public async Task OfTwoRunningEnrolments_BothEnd()
    {
        await ScoredInRiyadhAsync("Draft");
        await MoveAsync(w.GroupB, w.T3);
        await Factory.ExecuteAsync("update students.enrolments set \"Status\" = 1, \"EndTermId\" = null, \"StartTermId\" = @t2", ("t2", w.T2));

        await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T3);

        Assert.Equal(["RUH T2-T2 Moved", "RUH T2-T2 Moved", "JED T3- Enrolled"], await EnrolmentsAsync());
    }

    /// <summary>The year was completed and is open again, and the enrolments of it do not run yet.</summary>
    [Fact]
    public async Task InAReopenedYear_TheCompletedEnrolmentAndTheEndedOne_AreBothReplaced()
    {
        await ScoredInRiyadhAsync("Published");
        await MoveAsync(w.GroupB, w.T3);
        await SendAsync(ahmed, HttpMethod.Post, $"{Education}/academic-years/{w.Year}/complete", new { });
        await Factory.ProcessOutboxAsync();
        await SendAsync(ahmed, HttpMethod.Post, $"{Education}/academic-years/{w.Year}/activate", new { });
        Assert.Equal(["RUH T2-T2 Moved", "RUH T3- Completed"], await EnrolmentsAsync());
        string before = await SavedAsync();

        Guid now = (await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T2)).GetProperty("id").GetGuid();
        await Factory.ProcessOutboxAsync();

        Assert.Equal(before, await SavedAsync());
        Assert.Equal([now], await HangOnAsync());
        Assert.Equal(["JED T2- Enrolled"], await EnrolmentsAsync());
    }

    /// <summary>Nothing of it changes.</summary>
    [Theory]
    [InlineData("Moved")]
    [InlineData("Withdrawn")]
    public async Task AnEnrolmentThatEndedBeforeTheTransfer_StaysAsItIs(string ended)
    {
        await ScoredInRiyadhAsync("Submitted");
        if (ended == "Moved")
        {
            await MoveAsync(w.GroupB, w.T3);
        }
        else
        {
            await WithdrawAsync(w.T2);
        }

        string before = await SavedAsync();

        await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T3);

        Assert.Equal(before, await SavedAsync());
        Assert.Equal([enrolment], await HangOnAsync());
        Assert.Equal([$"RUH T2-T2 {ended}", "JED T3- Enrolled"], await EnrolmentsAsync());
    }

    // ---------------------------------------------------------------- every new enrolment

    /// <summary>In 1A since the first term, with a mark and a level for the second one, and in 1B from then on: moved there, or withdrawn after the first term and enrolled
    /// again. The year result stays where it is.</summary>
    [Theory]
    [InlineData("Moved", "Draft", "Draft", false)]
    [InlineData("Moved", "Submitted", "Submitted", false)]
    [InlineData("Moved", "Approved", "Approved", false)]
    [InlineData("Moved", "Published", "Approved", true)]
    [InlineData("Withdrawn", "Draft", "Draft", false)]
    [InlineData("Withdrawn", "Submitted", "Submitted", false)]
    [InlineData("Withdrawn", "Approved", "Approved", false)]
    [InlineData("Withdrawn", "Published", "Approved", true)]
    public async Task ANewEnrolmentInTheBranch_GetsWhatIsSavedForItsTerms_InTheStateThatItHad(string ended, string upTo, string marks, bool published)
    {
        await ScoredInRiyadhAsync(upTo, fromT1: true);
        await SaveMarkAsync(ahmed, w.GroupA, enrolment, 21m, w.T1);
        string before = await SavedAsync();

        Guid now = await InGroupBFromT2Async(ended);

        Assert.Equal(before, await SavedAsync());
        Assert.Equal([$"RUH T1-T1 {ended}", "RUH T2- Enrolled"], await EnrolmentsAsync());
        Assert.Equal((21m, enrolment), Assert.Single(await OnSheetAsync(w.GroupA, w.T1)));
        Assert.Empty(await OnSheetAsync(w.GroupA, w.T2));
        Assert.Equal((27.5m, now), Assert.Single(await OnSheetAsync(w.GroupB, w.T2)));
        Assert.Equal(now, await Factory.ScalarAsync<Guid>("select \"EnrolmentId\" from students.subject_term_levels"));
        Assert.Equal(enrolment, await Factory.ScalarAsync<Guid>("select \"EnrolmentId\" from students.year_results"));
        JsonElement year = await YearAsync(ahmed, $"{student}/results");
        Assert.Equal((27.5m, marks, published), Mark(year));
        Assert.Equal(("outstanding", marks, published), Level(year));
        Assert.Equal(95m, year.GetProperty("result").GetProperty("conductMark").GetDecimal());
    }

    /// <summary>Withdrawn after the first term. The mark and the level of the second one are still on that enrolment.</summary>
    [Fact]
    public async Task ATransfer_AlsoTakesWhatAnEnrolmentThatEndedBeforeIt_HasForItsTerms()
    {
        await ScoredInRiyadhAsync("Published", fromT1: true);
        await WithdrawAsync(w.T1);
        string before = await SavedAsync();

        Guid now = (await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T2)).GetProperty("id").GetGuid();

        Assert.Equal(before, await SavedAsync());
        Assert.Equal(["RUH T1-T1 Withdrawn", "JED T2- Enrolled"], await EnrolmentsAsync());
        Assert.Equal((27.5m, now), Assert.Single(await OnSheetAsync(w.GroupJ, w.T2)));
        Assert.Equal(now, await Factory.ScalarAsync<Guid>("select \"EnrolmentId\" from students.subject_term_levels"));
        Assert.Equal(enrolment, await Factory.ScalarAsync<Guid>("select \"EnrolmentId\" from students.year_results"));
    }

    /// <summary>Data from before: the student moved to 1B, and the mark for the third term stayed on the enrolment in 1A. It may have been entered again in 1B, and then that one
    /// counts. The log has the other one as deleted.</summary>
    [Theory]
    [InlineData(false, 33)]
    [InlineData(true, 12)]
    public async Task WhatAnEarlierMoveLeftBehind_GoesAlongToo_UnlessTheRunningEnrolmentHasItsOwn(bool enteredAgain, int expected)
    {
        await ScoredInRiyadhAsync("Draft", fromT1: true);
        Guid second = (await MoveAsync(w.GroupB, w.T2)).GetProperty("id").GetGuid();
        await SaveMarkAsync(ahmed, w.GroupB, second, 33m, w.T3);
        await Factory.ExecuteAsync("update students.subject_scores set \"EnrolmentId\" = @first where \"Mark\" = 33", ("first", enrolment));
        if (enteredAgain)
        {
            await SaveMarkAsync(ahmed, w.GroupB, second, 12m, w.T3);
        }

        Guid now = (await MoveAsync(w.GroupA, w.T3, second)).GetProperty("id").GetGuid();

        Assert.Equal((expected, now), Assert.Single(await OnSheetAsync(w.GroupA, w.T3)));
        Assert.Equal((27.5m, second), Assert.Single(await OnSheetAsync(w.GroupB, w.T2)));
        Assert.Equal(2, await Factory.ScalarAsync<long>("select count(*) from students.subject_scores"));
        Assert.Equal(enteredAgain ? 1 : 0, await Factory.ScalarAsync<long>("select count(*) from shared.audit_logs where entity_name = 'SubjectScore' and action = 3"));
    }

    /// <summary>Data from before: the mark and the level of the second term stayed on the enrolment in 1A. In 1B others were entered and cleared again, which leaves entries that
    /// hold nothing. Those do not count, also on the running enrolment.</summary>
    [Theory]
    [InlineData("mark", "Draft", "Draft", false)]
    [InlineData("mark", "Published", "Approved", true)]
    [InlineData("level", "Draft", "Draft", false)]
    [InlineData("level", "Published", "Approved", true)]
    public async Task AnEntryThatWasCleared_DoesNotTakeThePlaceOfOneThatHoldsSomething(string entry, string upTo, string status, bool published)
    {
        await ScoredInRiyadhAsync(upTo, fromT1: true);
        Guid second = (await MoveAsync(w.GroupB, w.T2)).GetProperty("id").GetGuid();
        await Factory.ExecuteAsync("update students.subject_scores set \"EnrolmentId\" = @first; update students.subject_term_levels set \"EnrolmentId\" = @first", ("first", enrolment));
        if (entry == "mark")
        {
            await SaveMarkAsync(ahmed, w.GroupB, second, 12m);
            await SaveMarkAsync(ahmed, w.GroupB, second, null);
        }
        else
        {
            await SaveLevelAsync(w.GroupB, second, "outstanding");
            await SaveLevelAsync(w.GroupB, second, null);
        }

        await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T2);

        JsonElement year = await YearAsync(ahmed, $"{student}/results");
        Assert.Equal((27.5m, status, published), Mark(year));
        Assert.Equal(("outstanding", status, published), Level(year));
    }

    /// <summary>Data from before: an enrolment that starts in the third term has the mark and the level of the second one. The transfer from the third term replaces it.</summary>
    [Fact]
    public async Task WhatAReplacedEnrolmentHasForAnEarlierTerm_GoesAlongToo()
    {
        await ScoredInRiyadhAsync("Approved");
        await Factory.ExecuteAsync("update students.enrolments set \"StartTermId\" = @t3", ("t3", w.T3));
        string before = await SavedAsync();

        Guid now = (await TransferAsync(Jeddah, w.G1, w.GroupJ, w.T3)).GetProperty("id").GetGuid();

        Assert.Equal(before, await SavedAsync());
        Assert.Equal([now], await HangOnAsync());
    }

    [Theory]
    [InlineData("Moved")]
    [InlineData("Withdrawn")]
    public async Task AGuardian_StillSeesWhatWasPublished_InTheNewGroup(string ended)
    {
        await ScoredInRiyadhAsync("Published", fromT1: true);
        await FamilyTests.AddGuardianAsync(ahmed, student,
            new { parent = FamilyTests.Father("1000000602", "0505550602", "p602@parents.test"), link = new { relation = "Father", hasAccess = true } });
        using HttpClient parent = await ScoreTests.ParentAsync(Factory, "p602@parents.test", "0505550602");

        await InGroupBFromT2Async(ended);

        JsonElement year = await YearAsync(parent, $"my-children/{student}/results");
        Assert.Equal((27.5m, "Approved", true), Mark(year));
        Assert.Equal(("outstanding", "Approved", true), Level(year));
        Assert.Equal(95m, year.GetProperty("result").GetProperty("conductMark").GetDecimal());
    }

    /// <summary>Noura teaches Mathematics in 1B. In 1A the student is on no sheet of the second term any more, whichever enrolment is named.</summary>
    [Theory]
    [InlineData("Moved")]
    [InlineData("Withdrawn")]
    public async Task TheTeacherOfTheNewGroup_GoesOnWithThem_AndTheOldGroupDoesNot(string ended)
    {
        await ScoredInRiyadhAsync("Submitted", fromT1: true);
        Guid component = (await SheetAsync(ahmed, w.GroupA)).GetProperty("components")[0].GetProperty("id").GetGuid();
        await SendAsync(ahmed, HttpMethod.Post, $"{Education}/branches/{Riyadh}/assignments",
            new { userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Math, groupId = w.GroupB, role = "Lead" }, HttpStatusCode.Created);
        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);

        Guid now = await InGroupBFromT2Async(ended);

        JsonElement row = Assert.Single((await SaveMarkAsync(noura, w.GroupB, now, 29m)).GetProperty("rows").EnumerateArray());
        Assert.Equal((now, 29m), (row.GetProperty("enrolmentId").GetGuid(), row.GetProperty("marks")[0].GetProperty("mark").GetDecimal()));
        foreach (Guid of in new[] { enrolment, now })
        {
            await SendAsync(ahmed, HttpMethod.Put, Sheets, new
            {
                groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Math, entries = new[] { new { enrolmentId = of, componentId = component, mark = 5 } },
            }, HttpStatusCode.BadRequest);
        }

        Assert.Equal((29m, "Draft", false), Mark(await YearAsync(ahmed, $"{student}/results")));
    }

    [Fact]
    public async Task AfterAMoveToAnotherGrade_TheyStayWithTheirSubjects()
    {
        await ScoredInRiyadhAsync("Approved", fromT1: true);
        string before = await SavedAsync();

        Guid now = (await SendAsync(ahmed, HttpMethod.Post, $"{Students}/enrolments/{enrolment}/move",
            new { gradeId = w.G2, groupId = w.Group2A, fromTermId = w.T2 })).GetProperty("id").GetGuid();

        Assert.Equal(before, await SavedAsync());
        Assert.Equal(new[] { enrolment, now }.Order(), (await HangOnAsync()).Order());
        JsonElement year = await YearAsync(ahmed, $"{student}/results");
        Assert.Equal(w.G2, year.GetProperty("gradeId").GetGuid());
        Assert.Equal((27.5m, "Approved", false), Mark(year));
        Assert.Equal(("outstanding", "Approved", false), Level(year));
        Assert.Empty((await SendAsync(ahmed, HttpMethod.Get, $"{Sheets}?groupId={w.Group2A}&termId={w.T2}&gradeSubjectId={w.G2Math}"))
            .GetProperty("rows").EnumerateArray().Single().GetProperty("marks").EnumerateArray());
    }

    /// <summary>The year is completed after it, and runs again: the new enrolment has everything, and the student is in the results of its group alone.</summary>
    [Theory]
    [InlineData("Moved")]
    [InlineData("Withdrawn")]
    public async Task AtTheEndOfTheYear_AndAfterItsReopening_TheNewGroupHasThem(string ended)
    {
        await ScoredInRiyadhAsync("Approved", fromT1: true);
        Guid now = await InGroupBFromT2Async(ended);
        foreach ((string step, string status) in new[] { ("complete", "Completed"), ("activate", "Enrolled") })
        {
            await SendAsync(ahmed, HttpMethod.Post, $"{Education}/academic-years/{w.Year}/{step}", new { });
            await Factory.ProcessOutboxAsync();

            Assert.Equal([$"RUH T1-T1 {ended}", $"RUH T2- {status}"], await EnrolmentsAsync());
            Assert.Empty((await SendAsync(ahmed, HttpMethod.Get, $"{Students}/results/groups/{w.GroupA}")).EnumerateArray());
            JsonElement year = Assert.Single((await SendAsync(ahmed, HttpMethod.Get, $"{Students}/results/groups/{w.GroupB}")).EnumerateArray()).GetProperty("year");
            Assert.Equal(now, year.GetProperty("enrolmentId").GetGuid());
            Assert.Equal((27.5m, "Approved", false), Mark(year));
            Assert.Equal((27.5m, now), Assert.Single(await OnSheetAsync(w.GroupB, w.T2)));
        }

        await SaveMarkAsync(ahmed, w.GroupB, now, 29m);
    }

    // ---------------------------------------------------------------- the school

    private async Task<Guid> GroupAsync(Guid branch, string code, Guid grade) => (await SendAsync(ahmed, HttpMethod.Post, $"{Education}/branches/{branch}/groups",
        new { academicYearId = w.Year, code, nameAr = code, nameEn = code, gradeId = grade }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    /// <summary>The enrolments that marks, levels and year results hang on.</summary>
    private Task<Guid[]> HangOnAsync() => Factory.ScalarAsync<Guid[]>("""
        select array_agg("EnrolmentId") from (select "EnrolmentId" from students.subject_scores
            union select "EnrolmentId" from students.subject_term_levels union select "EnrolmentId" from students.year_results) rows
        """);

    /// <summary>In 1A in Riyadh since the second term, the current one: 27.5 of 30 in Mathematics, "outstanding" in Science, and a year result with 95 for conduct.</summary>
    /// <param name="fromT1">In 1A since the first term already.</param>
    private async Task ScoredInRiyadhAsync(string upTo, bool fromT1 = false)
    {
        ahmed = await AhmedAsync();
        w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SendAsync(ahmed, HttpMethod.Put, $"{Education}/grade-subjects/{w.G1Math}/scale", new
        {
            maxMark = 100, passMark = 60,
            components = new[] { (1, 30), (2, 30), (3, 40) }.Select(c => new { termSequence = c.Item1, nameAr = "درجة", nameEn = "Mark", maxMark = c.Item2 }),
        });
        await SendAsync(ahmed, HttpMethod.Put, $"{Education}/grade-subjects/{w.G1Science}/scale", new { maxMark = 100, passMark = 60, resultLayout = "MasteryLevels" });
        student = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1960000001")).GetProperty("id").GetGuid();
        enrolment = (await SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA, startTermId = fromT1 ? w.T1 : w.T2, studySystem = "انتساب" },
            HttpStatusCode.Created)).GetProperty("id").GetGuid();

        await SaveMarkAsync(ahmed, w.GroupA, enrolment, 27.5m);
        await SaveLevelAsync(w.GroupA, enrolment, "outstanding");
        JsonElement saved = await SendAsync(ahmed, HttpMethod.Put, ResultOf(enrolment), new { conductMark = 95 });

        foreach (string step in upTo switch { "Submitted" => ["submit"], "Approved" => ["submit", "approve"], "Published" => ["submit", "approve", "publish"], _ => Array.Empty<string>() })
        {
            await SendAsync(ahmed, HttpMethod.Post, $"{Sheets}/{step}", new { groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Math });
            await SendAsync(ahmed, HttpMethod.Post, $"{Sheets}/{step}", new { groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Science, period = 1 });
            if (step != "submit")
            {
                saved = await SendAsync(ahmed, HttpMethod.Post, $"{ResultOf(enrolment)}/{step}", null, version: saved.GetProperty("version").GetUInt32());
            }
        }
    }

    private static Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, uint? version = null) =>
        SchoolWorld.SendAsync(client, method, url, body, expected, version);

    private static string ResultOf(Guid enrolment) => $"{Students}/enrolments/{enrolment}/year-result";

    private Task<JsonElement> TransferAsync(Guid branch, Guid grade, Guid group, Guid? from = null) =>
        SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer", new { toBranchId = branch, gradeId = grade, groupId = group, fromTermId = from });

    /// <summary>To another group in Riyadh.</summary>
    private Task<JsonElement> MoveAsync(Guid group, Guid from, Guid? of = null) =>
        SendAsync(ahmed, HttpMethod.Post, $"{Students}/enrolments/{of ?? enrolment}/move", new { groupId = group, fromTermId = from });

    /// <summary>From 1A to 1B in the second term, by a move, or by a withdrawal after the first term and enrolling again. Returns the new enrolment.</summary>
    private async Task<Guid> InGroupBFromT2Async(string ended)
    {
        if (ended == "Moved")
        {
            return (await MoveAsync(w.GroupB, w.T2)).GetProperty("id").GetGuid();
        }

        await WithdrawAsync(w.T1);
        return (await SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupB, startTermId = w.T2 },
            HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private Task<JsonElement> WithdrawAsync(Guid last) =>
        SendAsync(ahmed, HttpMethod.Post, $"{Students}/enrolments/{enrolment}/withdraw", new { lastTermId = last });

    /// <summary>The enrolments of the student, the first one first, as "branch first term-last term status".</summary>
    private async Task<string[]> EnrolmentsAsync()
    {
        Dictionary<Guid, string> branches = new() { [Riyadh] = "RUH", [Jeddah] = "JED" };
        return [.. (await SendAsync(ahmed, HttpMethod.Get, $"{Students}/{student}/enrolments")).EnumerateArray().Reverse().Select(e =>
            $"{branches[e.GetProperty("branchId").GetGuid()]} {e.GetProperty("startTermNameEn").GetString()}-{e.GetProperty("endTermNameEn").GetString()} {e.GetProperty("status").GetString()}")];
    }

    private async Task<JsonElement> SaveMarkAsync(HttpClient client, Guid group, Guid of, decimal? mark, Guid? term = null)
    {
        Guid component = (await SheetAsync(client, group, term)).GetProperty("components")[0].GetProperty("id").GetGuid();
        return await SendAsync(client, HttpMethod.Put, Sheets,
            new { groupId = group, termId = term ?? w.T2, gradeSubjectId = w.G1Math, entries = new[] { new { enrolmentId = of, componentId = component, mark } } });
    }

    /// <summary>In Science, for the first period of the second term.</summary>
    private async Task SaveLevelAsync(Guid group, Guid of, string? code)
    {
        Guid? level = code is null ? null : (await SendAsync(ahmed, HttpMethod.Get, $"{Students}/lists/mastery-levels")).EnumerateArray()
            .Single(l => l.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
        await SendAsync(ahmed, HttpMethod.Put, Sheets,
            new { groupId = group, termId = w.T2, gradeSubjectId = w.G1Science, period = 1, entries = new[] { new { enrolmentId = of, masteryLevelId = level } } });
    }

    /// <summary>The marks on the sheet of Mathematics, with the enrolment that each is of.</summary>
    private async Task<(decimal Mark, Guid Enrolment)[]> OnSheetAsync(Guid group, Guid term) => [.. (await SheetAsync(ahmed, group, term)).GetProperty("rows").EnumerateArray()
        .Select(r => (r.GetProperty("marks")[0].GetProperty("mark").GetDecimal(), r.GetProperty("enrolmentId").GetGuid()))];

    /// <summary>The sheet of Mathematics of Grade 1, in the second term when none is named.</summary>
    private Task<JsonElement> SheetAsync(HttpClient client, Guid group, Guid? term = null) =>
        SendAsync(client, HttpMethod.Get, $"{Sheets}?groupId={group}&termId={term ?? w.T2}&gradeSubjectId={w.G1Math}");

    /// <summary>The results of the one year.</summary>
    private static async Task<JsonElement> YearAsync(HttpClient client, string results) =>
        Assert.Single((await SendAsync(client, HttpMethod.Get, $"{Students}/{results}")).EnumerateArray());

    private static JsonElement Subject(JsonElement year, Guid subject) =>
        year.GetProperty("subjects").EnumerateArray().Single(s => s.GetProperty("gradeSubjectId").GetGuid() == subject);

    /// <summary>In Mathematics of Grade 1, in the second term.</summary>
    private (decimal Mark, string? Status, bool Published) Mark(JsonElement year)
    {
        JsonElement mark = Subject(year, w.G1Math).GetProperty("marks").EnumerateArray().Single(m => m.GetProperty("termSequence").GetInt32() == 2);
        return (mark.GetProperty("mark").GetDecimal(), mark.GetProperty("status").GetString(), mark.GetProperty("published").GetBoolean());
    }

    private (string? Code, string? Status, bool Published) Level(JsonElement year)
    {
        JsonElement level = Assert.Single(Subject(year, w.G1Science).GetProperty("levels").EnumerateArray());
        return (level.GetProperty("code").GetString(), level.GetProperty("status").GetString(), level.GetProperty("published").GetBoolean());
    }

    /// <summary>Every column of the marks, the levels and the year results but the enrolment that they hang on: also who entered and approved them, and when.</summary>
    private Task<string> SavedAsync() => Factory.ScalarAsync<string>("""
        select coalesce(string_agg((row - 'EnrolmentId')::text, '|' order by row->>'Id'), '') from (
            select to_jsonb(t) as row from students.subject_scores t
            union all select to_jsonb(t) from students.subject_term_levels t
            union all select to_jsonb(t) from students.year_results t) rows
        """);
}
