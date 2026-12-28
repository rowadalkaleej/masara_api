using System.Globalization;
using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 76: what a guardian sees of their child's diagnosis, and what a Supervisor hides from them.</summary>
public sealed class GuardianViewTests(ApiFactory factory) : GuardianViewTestBase(factory)
{
    [Fact]
    public async Task AGuardian_SeesTheMedicalDiagnosesOfTheirChildWithTheirFiles_AndTheFacts_WithoutTheNotesOfTheStaff()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await SendAsync(w.Huda, HttpMethod.Put, $"{Diagnosis}/students/{w.Student}/facts",
            new { noorCategory = "توحد", disabilityCardNumber = "1234", disabilityCardExpiry = "2030-01-31" }, HttpStatusCode.OK);
        Guid first = Id(await AddAsync(w.Huda, w.Student, new
        {
            diagnosisId = w.Catalog.Autism, subtypeCode = "CLASSIC", severity = "Severe", reportCode = "SECRET-CODE", diagnosedOn = "2026-01-02",
            bodyType = "DiagnosisCentre", bodyName = "مركز الأمل", professionalName = "د. منى", reportNumber = "77", reportDate = "2026-01-05",
            recommendations = "جلسات نطق.", notes = "SECRET-NOTES",
        }));
        Guid second = Id(await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.HearingLoss }));
        Guid report = await AttachFileAsync(w.Huda, first, "report.pdf");
        Guid scale = await AttachFileAsync(w.Huda, first, "scale.pdf", "ScoreSheet");

        JsonElement page = await ViewAsync(guardian, w.Student);

        Assert.Equal("educationalDiagnoses facts medicalDiagnoses student", Fields(page));
        Assert.Equal("سالم خالد محمد التجريبي", Text(page.GetProperty("student"), "fullNameAr"));
        JsonElement facts = page.GetProperty("facts");
        Assert.Equal("disabilityCardExpiry disabilityCardNumber noorCategory", Fields(facts));
        Assert.Equal(("توحد", "1234", "2030-01-31"), (Text(facts, "noorCategory"), Text(facts, "disabilityCardNumber"), Text(facts, "disabilityCardExpiry")));

        // The newest first.
        JsonElement[] records = Records(page);
        Assert.Equal([second, first], records.Select(Id));
        JsonElement record = records[1];
        Assert.Equal(
            "bodyName bodyType category diagnosedOn diagnosis enteredAt files id professionalName recommendations reportDate reportNumber severity state subtype",
            Fields(record));
        Assert.Equal(("ASD", "DEV", "CLASSIC", "Severe", "2026-01-02", "DiagnosisCentre", "مركز الأمل"),
            (Text(record.GetProperty("diagnosis"), "code"), Text(record.GetProperty("category"), "code"), Text(record.GetProperty("subtype"), "code"),
                Text(record, "severity"), Text(record, "diagnosedOn"), Text(record, "bodyType"), Text(record, "bodyName")));
        Assert.Equal(("د. منى", "77", "2026-01-05", "جلسات نطق.", "Current"),
            (Text(record, "professionalName"), Text(record, "reportNumber"), Text(record, "reportDate"), Text(record, "recommendations"), Text(record, "state")));
        AssertNow(record, "enteredAt");
        Assert.Empty(Files(records[0]));
        JsonElement[] files = Files(record);
        Assert.Equal([report, scale], files.Select(Id));
        Assert.Equal("attachedAt contentType fileName id kind sizeBytes", Fields(files[0]));
        Assert.Equal(("Report", "report.pdf", "application/pdf", 16L),
            (Text(files[0], "kind"), Text(files[0], "fileName"), Text(files[0], "contentType"), files[0].GetProperty("sizeBytes").GetInt64()));

        // What the staff wrote for each other, and who they are.
        AssertWithout(page, "SECRET", "huda");
    }

    [Fact]
    public async Task AGuardian_OpensAFileOfTheirChild_LoggedWithWhoAndWhen_AndAnUploadThatWaitsIsNotThere()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid record = Id(await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism }));
        Guid file = await AttachFileAsync(w.Huda, record, "تقرير.pdf");
        Guid upload = Id(await ReadAsync(guardian.UploadAsync($"{MyChild(w.Student)}/report-uploads", Pdf), HttpStatusCode.Created));

        // The file of another child, asked for as if it were this one's.
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        Guid others = await AttachFileAsync(w.Huda, Id(await AddAsync(w.Huda, other, new { diagnosisId = w.Catalog.Autism })), "other.pdf");

        HttpResponseMessage opened = await guardian.GetAsync(TestApi.Url(MyFile(w.Student, file)));

        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        Assert.Equal(Pdf, await opened.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", opened.Content.Headers.ContentType!.MediaType);
        Assert.Equal("تقرير.pdf", opened.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.True(opened.Headers.CacheControl is { Private: true, NoCache: true });
        Assert.Equal("nosniff", Assert.Single(opened.Headers.GetValues("X-Content-Type-Options")));

        // In the log the staff's openings are in.
        await OpenAsync(w.Huda, file);
        JsonElement[] openings = await OpeningsAsync(w.Huda, file);
        Assert.Equal([await HudaIdAsync(), await GuardianIdAsync()], openings.Select(o => Id(o.GetProperty("openedBy"))));
        AssertNow(openings[1], "openedAt");

        foreach (Guid missing in new[] { upload, others, Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, FileNotFound, guardian.GetAsync(TestApi.Url(MyFile(w.Student, missing))));
        }

        Assert.Equal([file], Files(Assert.Single(Records(await ViewAsync(guardian, w.Student)))).Select(Id));
        Assert.Empty(await OpeningsAsync(w.Huda, others));

        // Without its log entry the file is not served.
        await WhileNoRowCanBeAddedAsync("medical_file_openings", async () =>
            Assert.Equal(HttpStatusCode.InternalServerError, (await guardian.GetAsync(TestApi.Url(MyFile(w.Student, file)))).StatusCode));
    }

    [Fact]
    public async Task AnApprovedDiagnosis_IsReadInFull_WithoutInternalNotes_TheNamesOfTheStaff_OrTheReviewDate()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid talk = w.Entries.SkillArea;
        Guid checklist = await CreateChecklistAsync(w, "EARLY", w.Entries.Speech, Item("Points", "Understands", talk), Item("Follows", "Understands", talk), Item("Jumps", "Moves", talk));
        JsonElement speech = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId);
        speech = await ReadAsync(TryAddChecklistAsync(w.Mohamed, speech, checklist));
        (Guid eye, Guid words, Guid name) = (Id(ItemOf(speech, w.Entries.Eye)), Id(ItemOf(speech, w.Entries.Words)), Id(ItemOf(speech, w.Entries.Name)));
        (Guid points, Guid follows) = (Id(ItemNamed(speech, "Points")), Id(ItemNamed(speech, "Follows")));
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(speech),
            [
                Answer(eye, rating: 6, note: "SECRET-ITEM", isNoteInternal: true), Answer(words, value: 19, note: "قالها في البيت."), YesNo(name, "No"),
                YesNo(points, "Yes"), YesNo(follows, "No"),
            ],
            [Tool(w.Entries.Articulation, "2026-01-10", ("المجموع", "85"))], "يتواصل بالإشارة.", "يحب الموسيقى.", "جلسات نطق.", "نراه يتقدم."));
        await ReadAsync(TrySignWithAsync(w.Mohamed, Id(speech),
            [Propose(eye, "Monitor", 7, "SECRET-PROPOSAL"), Propose(words, "NoAction", 8), Propose(name, "AddToIep", 9), Propose(follows, "AddToIep", 6)]));
        JsonElement psychology = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);
        await ReadAsync(TrySaveAsync(w.Huda, Id(psychology), note: "SECRET-SECTION", isNoteInternal: true));
        await ReadAsync(TryOutsideReportAsync(w.Huda, Id(psychology), "SECRET-CENTRE", Pdf, "SECRET-REPORT.pdf"));
        await ReadAsync(TrySignAsync(w.Huda, Id(psychology)));
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(w.World.Catalog.Developmental,
        [
            Propose(name, "AddToIep", 1, "هدف أول."), Propose(eye, "Monitor", 2, "SECRET-DECISION", isNoteInternal: true),
            Propose(follows, "Monitor", 3), Propose(words, "NoAction"),
        ], "UnderObservation", "Severe", "جلستان في الأسبوع.", InDays(20))));

        JsonElement summary = Assert.Single(ListOf(await ViewAsync(guardian, w.Student), "educationalDiagnoses"));
        JsonElement read = await GetAsync(guardian, MyDiagnosis(w.Student, w.Diagnosis));

        Assert.Equal("approvedAt id purpose", Fields(summary));
        Assert.Equal((w.Diagnosis, "FirstDiagnosis"), (Id(summary), Text(summary, "purpose")));
        AssertNow(summary, "approvedAt");
        Assert.Equal("approvedAt category degree id outcome purpose recommendations sections startedAt", Fields(read));
        Assert.Equal((w.Diagnosis, "FirstDiagnosis", "DEV", "Severe", "جلستان في الأسبوع.", "UnderObservation"),
            (Id(read), Text(read, "purpose"), Text(read.GetProperty("category"), "code"), Text(read, "degree"), Text(read, "recommendations"), Text(read, "outcome")));
        AssertNow(read, "startedAt");
        AssertNow(read, "approvedAt");

        JsonElement[] sections = SectionsOf(read);
        Assert.Equal([Id(speech), Id(psychology)], sections.Select(Id));
        JsonElement section = sections[0];
        Assert.Equal("checklists discipline id items needs note observations ratingMeanings skillAreas strengths tools", Fields(section));
        Assert.Equal(("SPEECH", "يحب الموسيقى.", "جلسات نطق.", "يتواصل بالإشارة.", "نراه يتقدم."),
            (Text(section.GetProperty("discipline"), "code"), Text(section, "strengths"), Text(section, "needs"), Text(section, "observations"), Text(section, "note")));
        JsonElement tool = Assert.Single(ListOf(section, "tools"));
        JsonElement score = Assert.Single(ListOf(tool, "scores"));
        Assert.Equal(("ARTIC", "2026-01-10", "المجموع", "85"),
            (Text(tool.GetProperty("tool"), "code"), Text(tool, "appliedOn"), Text(score, "name"), Text(score, "value")));

        JsonElement[] items = ItemsOf(section);
        Assert.Equal(6, items.Length);
        Assert.All(items, i => Assert.Equal(
            "answer decision decisionNote direction id isWeakPoint nameAr nameEn note rating skillArea target type unit value", Fields(i)));
        JsonElement Of(Guid id) => items.Single(i => Id(i) == id);
        Assert.Equal(("Entry EYE", "Rating", "TALK", 6, true, "Monitor"),
            (Text(Of(eye), "nameEn"), Text(Of(eye), "type"), Text(Of(eye).GetProperty("skillArea"), "code"), Of(eye).GetProperty("rating").GetInt32(),
                Is(Of(eye), "isWeakPoint"), Text(Of(eye), "decision")));
        Assert.True(IsNull(Of(eye), "note") && IsNull(Of(eye), "decisionNote"));
        Assert.Equal((19m, 20m, "HigherIsBetter", "words", "قالها في البيت.", true, "NoAction"),
            (Of(words).GetProperty("value").GetDecimal(), Of(words).GetProperty("target").GetDecimal(), Text(Of(words), "direction"),
                Text(Of(words).GetProperty("unit"), "en"), Text(Of(words), "note"), Is(Of(words), "isWeakPoint"), Text(Of(words), "decision")));
        Assert.Equal(("No", true, "AddToIep", "هدف أول."), (Text(Of(name), "answer"), Is(Of(name), "isWeakPoint"), Text(Of(name), "decision"), Text(Of(name), "decisionNote")));
        Assert.Equal(("Yes", false, null), (Text(Of(points), "answer"), Is(Of(points), "isWeakPoint"), Text(Of(points), "decision")));

        // One of the two answered items is achieved, and nothing in Moves is answered.
        JsonElement area = Assert.Single(ListOf(section, "skillAreas"));
        Assert.Equal(("TALK", 50m), (Text(area.GetProperty("skillArea"), "code"), area.GetProperty("percentage").GetDecimal()));
        JsonElement list = Assert.Single(ListOf(section, "checklists"));
        Assert.Equal("name sections", Fields(list));
        Assert.Equal("Checklist EARLY", Text(list.GetProperty("name"), "en"));
        Assert.Equal([("Understands", "50"), ("Moves", "null")],
            SectionsOf(list).Select(s => (Text(s.GetProperty("name"), "en"), s.GetProperty("percentage").ValueKind == JsonValueKind.Null
                ? "null" : s.GetProperty("percentage").GetDecimal().ToString("0", CultureInfo.InvariantCulture))));
        Assert.Equal((await GetAsync(w.Huda, SectionUrl(Id(speech)))).GetProperty("ratingMeanings").GetRawText(), section.GetProperty("ratingMeanings").GetRawText());
        Assert.NotEmpty(ListOf(section, "ratingMeanings"));

        // An internal note is null, as one that was never written, and nothing says who works on it or when it is reviewed.
        Assert.True(IsNull(sections[1], "note"));
        AssertWithout(read, "SECRET", "Al-Otaibi", "huda", w.MohamedId.ToString(), (await HudaIdAsync()).ToString(), InDays(20), "internal", "hidden", "review", "outside");
    }

    [Fact]
    public async Task UntilItIsApproved_AndOnceItIsCancelled_NothingOfADiagnosisReachesTheGuardian()
    {
        using DiagnosisWorld start = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        // With nothing on file the student information is there.
        JsonElement empty = await ViewAsync(guardian, start.Student);
        Assert.Equal(start.Student, Id(empty.GetProperty("student")));
        Assert.True(IsNull(empty.GetProperty("facts"), "noorCategory"));
        Assert.Empty(Records(empty));

        await AddAsync(start.Huda, start.Student, new { diagnosisId = start.Catalog.Autism });
        string before = (await ViewAsync(guardian, start.Student)).GetRawText();
        Guid diagnosis = await StartAsync(start.Huda, start.Student);
        await AssertUnseenAsync();
        JsonElement picked = SectionsOf(await ReadAsync(TryPickAsync(start.Huda, diagnosis, await DisciplineAsync(start), null), HttpStatusCode.Created))[0];
        await ReadAsync(TrySaveAsync(start.Huda, Id(picked), observations: "SECRET-OBSERVATION", strengths: "SECRET-STRENGTH"));
        await AssertUnseenAsync();
        await ReadAsync(TrySignAsync(start.Huda, Id(picked)));
        Assert.Equal("Submitted", Text(await GetAsync(start.Huda, DiagnosisUrl(diagnosis)), "state"));
        await AssertUnseenAsync();
        await ReadAsync(TryCancelAsync(start.Huda, diagnosis));
        await AssertUnseenAsync();

        // The page is the same to the letter, so nothing in it says that there is a diagnosis.
        async Task AssertUnseenAsync()
        {
            Assert.Equal(before, (await ViewAsync(guardian, start.Student)).GetRawText());
            await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, guardian.GetAsync(TestApi.Url(MyDiagnosis(start.Student, diagnosis))));
        }
    }

    [Fact]
    public async Task OnlyTheChildsGuardianWithAccess_OpensTheseRoutes_AlsoWhenTheyWorkForTheSchool()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid record = Id(Records(await PageAsync(w.Huda, w.Student))[0]);
        Guid file = await AttachFileAsync(w.Huda, record, "report.pdf");
        await ApproveAsync(await SubmitAsync(w));
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        using HttpClient otherGuardian = await GuardianAsync("0580000002");
        using HttpClient sara = await SaraAsync();
        using HttpClient admin = await AdminAsync();
        using HttpClient withoutAccess = await MotherAsync(w.Ahmed, w.Student, hasAccess: false);
        string[] routes =
        [
            $"{MyChild(w.Student)}/diagnosis", MyDiagnosis(w.Student, w.Diagnosis), MyFile(w.Student, file), $"{MyChild(w.Student)}/parent-items",
        ];

        foreach (HttpClient other in new[] { otherGuardian, withoutAccess, w.Huda, w.Layla, w.Ahmed, w.Mohamed, w.Omar, sara, admin })
        {
            foreach (string route in routes)
            {
                await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, other.GetAsync(TestApi.Url(route)));
            }
        }

        using HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url(routes[0]))).StatusCode);
        Assert.Empty(await OpeningsAsync(w.Huda, file));

        // His Supervisor, once she is his guardian as well, sees what any guardian sees.
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/parents",
            new { userId = await HudaIdAsync(), link = new { relation = "Mother", hasAccess = true } }, HttpStatusCode.Created);
        foreach (string route in routes[..2])
        {
            string hers = (await GetAsync(w.Huda, route)).GetRawText();
            Assert.Equal((await GetAsync(guardian, route)).GetRawText(), hers);
            Assert.DoesNotContain("SECRET-SECTION-NOTE", hers, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task WhatIsHiddenOfTheMedicalDiagnoses_IsGoneForTheGuardian_WithItsFiles_UntilItIsShown()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid autism = Id(await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism }));
        Guid adhd = Id(await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Adhd }));
        Guid report = await AttachFileAsync(w.Huda, autism, "report.pdf");
        Guid scale = await AttachFileAsync(w.Huda, autism, "scale.pdf");

        await HideAsync(w.Huda, OfFile, report);
        await AssertSeesAsync([adhd, autism], [scale]);

        // A record takes its files with it, and brings back only those that are not hidden themselves.
        await HideAsync(w.Huda, OfRecord, autism);
        await AssertSeesAsync([adhd], []);
        AssertWithout(await ViewAsync(guardian, w.Student), "ASD", autism.ToString(), "scale.pdf", "hidden");
        await HideAsync(w.Huda, OfRecord, autism, isHidden: false);
        await AssertSeesAsync([adhd, autism], [scale]);
        await HideAsync(w.Huda, OfFile, report, isHidden: false);
        await AssertSeesAsync([adhd, autism], [report, scale]);

        async Task AssertSeesAsync(Guid[] records, Guid[] files)
        {
            JsonElement[] seen = Records(await ViewAsync(guardian, w.Student));
            Assert.Equal(records, seen.Select(Id));
            Assert.Equal(files, seen.SelectMany(Files).Select(Id));
            foreach (Guid file in new[] { report, scale })
            {
                HttpResponseMessage opened = await guardian.GetAsync(TestApi.Url(MyFile(w.Student, file)));
                Assert.Equal(files.Contains(file) ? HttpStatusCode.OK : HttpStatusCode.NotFound, opened.StatusCode);
            }
        }
    }

    [Fact]
    public async Task WhatIsHiddenOfAnApprovedDiagnosis_IsGoneForTheGuardian_UntilItIsShown()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement psychology = await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology);
        await ReadAsync(TrySignAsync(w.Huda, Id(psychology)));

        // Held back while it is still being filled.
        await HideAsync(w.Huda, OfSection, Id(psychology));
        Submitted s = await SubmitAsync(w);
        await ApproveAsync(s);
        await AssertSeesAsync(s.Section);
        AssertWithout(await GetAsync(guardian, MyDiagnosis(w.Student, w.Diagnosis)), "PSYCH", Id(psychology).ToString(), "hidden");

        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        Assert.Empty(ListOf(await ViewAsync(guardian, w.Student), "educationalDiagnoses"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, DiagnosisNotFound, guardian.GetAsync(TestApi.Url(MyDiagnosis(w.Student, w.Diagnosis))));

        // Showing the diagnosis leaves the section hidden.
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis, isHidden: false);
        await AssertSeesAsync(s.Section);
        await HideAsync(w.Huda, OfSection, Id(psychology), isHidden: false);
        await AssertSeesAsync(Id(psychology), s.Section);

        async Task AssertSeesAsync(params Guid[] sections)
        {
            Assert.Equal([w.Diagnosis], ListOf(await ViewAsync(guardian, w.Student), "educationalDiagnoses").Select(Id));
            Assert.Equal(sections, SectionsOf(await GetAsync(guardian, MyDiagnosis(w.Student, w.Diagnosis))).Select(Id));
        }
    }

    [Fact]
    public async Task Hiding_ChangesNothingForTheStaff_ButTheMark_AndNothingIsHiddenByDefault()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement section = await ThreeWeakPointsAsync(w);
        Guid record = Id(Records(await PageAsync(w.Huda, w.Student))[0]);
        Guid file = await AttachFileAsync(w.Huda, record, "report.pdf");
        string[] pages = [RecordsOf(w.Student), DiagnosisUrl(w.Diagnosis), SectionUrl(Id(section))];
        HttpClient[] readers = [w.Huda, w.Mohamed, w.Ahmed];
        string[] before = await ReadAllAsync();
        Assert.All(before, page => Assert.DoesNotContain("\"isHiddenFromGuardian\":true", page, StringComparison.Ordinal));

        foreach ((string part, Guid id) in new[] { (OfRecord, record), (OfFile, file), (OfDiagnosis, w.Diagnosis), (OfSection, Id(section)) })
        {
            await HideAsync(w.Huda, part, id);
        }

        // The versions are in these pages as well.
        string[] after = await ReadAllAsync();
        Assert.Equal(before, after.Select(page => page.Replace("\"isHiddenFromGuardian\":true", "\"isHiddenFromGuardian\":false", StringComparison.Ordinal)));
        JsonElement page = await PageAsync(w.Mohamed, w.Student);
        Assert.True(Is(Records(page)[0], "isHiddenFromGuardian") && Is(Files(Records(page)[0])[0], "isHiddenFromGuardian"));
        JsonElement diagnosis = await GetAsync(w.Mohamed, DiagnosisUrl(w.Diagnosis));
        Assert.True(Is(diagnosis, "isHiddenFromGuardian") && Is(SectionsOf(diagnosis)[0], "isHiddenFromGuardian"));
        Assert.True(Is(await GetAsync(w.Mohamed, SectionUrl(Id(section))), "isHiddenFromGuardian"));

        // Mohamed had the form open meanwhile.
        await ReadAsync(TrySaveAsync(w.Mohamed, Id(section), strengths: "يحب الموسيقى.", version: Version(section)));
        await OpenAsync(w.Mohamed, file);

        async Task<string[]> ReadAllAsync()
        {
            List<string> read = [];
            foreach (HttpClient reader in readers)
            {
                foreach (string url in pages)
                {
                    read.Add((await GetAsync(reader, url)).GetRawText());
                }
            }

            return [.. read];
        }
    }

    [Fact]
    public async Task TheSupervisorsOfTheBranchAndTheHeadSupervisor_HideAndShow_AndNobodyElse()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Speech, w.MohamedId));
        Guid record = Id(Records(await PageAsync(w.Huda, w.Student))[0]);
        Guid file = await AttachFileAsync(w.Huda, record, "report.pdf");
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient admin = await AdminAsync();
        (string Part, Guid Id, string NotFound)[] parts =
        [
            (OfRecord, record, "diagnosis.medical_diagnoses.not_found"), (OfFile, file, FileNotFound),
            (OfDiagnosis, w.Diagnosis, DiagnosisNotFound), (OfSection, section, NotFoundCode),
        ];

        foreach ((string part, Guid id, string notFound) in parts)
        {
            foreach (HttpClient reader in new[] { w.Mohamed, rami, sara, nora, w.Ahmed })
            {
                // Those who may not open the files do not learn that there is one.
                bool isUnseen = part == OfFile && (reader == rami || reader == nora);
                await AssertRefusedAsync(isUnseen ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden, isUnseen ? FileNotFound : "diagnosis.visibility.supervisor_only",
                    TryHideAsync(reader, part, id, true));
            }

            foreach (HttpClient outsider in new[] { w.Omar, guardian, admin })
            {
                await AssertRefusedAsync(HttpStatusCode.NotFound, notFound, TryHideAsync(outsider, part, id, true));
            }

            await AssertRefusedAsync(HttpStatusCode.NotFound, notFound, TryHideAsync(w.Huda, part, Guid.CreateVersion7(), true));
            await AssertInvalidAsync(TryHideAsync(w.Huda, part, id, null), "isHidden");
            Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from diagnosis.hidden_parts"));
            await HideAsync(w.Huda, part, id);
            await HideAsync(w.Layla, part, id, isHidden: false);
            await Factory.ExecuteAsync("delete from diagnosis.hidden_parts");
        }

        // The Head Supervisor in another branch as well.
        Guid jeddahs = Id(await AddAsync(w.Omar, await RegisterAsync(w.Ahmed, Jeddah, "1800000002"), new { diagnosisId = w.World.Catalog.Autism }));
        await HideAsync(w.Layla, OfRecord, jeddahs);

        foreach ((HttpClient reader, bool may) in new[] { (w.Huda, true), (w.Layla, true), (w.Mohamed, false), (sara, false), (w.Ahmed, false) })
        {
            Assert.Equal(may, Is(await PageAsync(reader, w.Student), "canHide"));
            Assert.Equal(may, Is(await GetAsync(reader, DiagnosisUrl(w.Diagnosis)), "canHide"));
        }
    }

    [Fact]
    public async Task HidingAndShowing_AreAuditedWithWhoReallyActed_AndDoingItTwiceChangesNothing()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid section = Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology));

        // Showing what was never hidden is nothing at all.
        await HideAsync(w.Huda, OfSection, section, isHidden: false);
        Assert.Empty(await AuditAsync(w.Ahmed, "HiddenPart"));

        // Two at the same moment, and once more.
        HttpResponseMessage[] together = await SendTogetherAsync(w.Diagnosis,
            () => TryHideAsync(w.Huda, OfSection, section, true), () => TryHideAsync(w.Huda, OfSection, section, true));
        Assert.All(together, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        await HideAsync(w.Layla, OfSection, section);
        await HideAsync(w.Layla, OfSection, section, isHidden: false);
        await HideAsync(w.Huda, OfSection, section, isHidden: false);

        JsonElement[] entries = await AuditAsync(w.Ahmed, "HiddenPart");
        Assert.Equal([("Create", "huda@masara.test"), ("Update", "layla@masara.test")],
            entries.OrderBy(e => Text(e, "action"), StringComparer.Ordinal).Select(e => (Text(e, "action"), Text(e, "userEmail"))));
        JsonElement hidden = entries.Single(e => Text(e, "action") == "Create");
        Assert.Equal(section.ToString(), Text(hidden.GetProperty("newValues"), "SectionId"));
        AssertNow(hidden, "timestamp");
        Assert.True(entries.Single(e => Text(e, "action") == "Update").GetProperty("newValues").TryGetProperty("ShownAt", out _));

        // Hidden a second time it is a new entry beside the first.
        await HideAsync(w.Huda, OfSection, section);
        Assert.Equal(3, (await AuditAsync(w.Ahmed, "HiddenPart")).Length);
    }

    private const string ToReadKey = "diagnosis.educational_diagnosis_to_read";
    private const string PartShownKey = "diagnosis.part_shown";

    [Fact]
    public async Task ADiagnosisHiddenAtItsApproval_IsNotAnnouncedToTheGuardian_UntilItIsShown()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient withoutAccess = await MotherAsync(w.Ahmed, w.Student, hasAccess: false);
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        Submitted s = await SubmitAsync(w);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await ApproveAsync(s);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(guardian, ToReadKey));
        Assert.Empty(Sent());
        Assert.Single(await ToldAsync(w.Mohamed, "diagnosis.educational_diagnosis_approved"));

        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis, isHidden: false);
        await DrainOutboxAsync();

        string link = $"/my-children/{w.Student}/diagnosis/{w.Diagnosis}";
        JsonElement told = Assert.Single(await ToldAsync(guardian, PartShownKey));
        Assert.Equal(link, Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        AssertWithout(told, "DEV", "Developmental", "اضطراب", "Autism", "توحد", "ASD", "Eligible", "SECRET", "hidden");
        string line = Assert.Single(Sent());
        Assert.Contains("Sms to +9665******01", line, StringComparison.Ordinal);
        Assert.EndsWith($"| مسارة | http://localhost:4200{link}", line.TrimEnd(), StringComparison.Ordinal);
        Assert.Empty(await ToldAsync(withoutAccess, PartShownKey));
        foreach (HttpClient staff in new[] { w.Huda, w.Layla, w.Mohamed, w.Ahmed })
        {
            Assert.Empty(await ToldAsync(staff, PartShownKey));
        }
    }

    [Fact]
    public async Task WhileTheStudentIsSuspended_TheGuardianSeesNothingOfIt_AndIsToldOfNothing_AndTheStaffGoOn()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await Suspending.AddBrotherAsync(w.Ahmed, Riyadh, w.Student, "1800000019");
        Guid record = Id(Records(await PageAsync(w.Huda, w.Student))[0]);
        await HideAsync(w.Huda, OfRecord, record);
        await Suspending.SuspendAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await HideAsync(w.Huda, OfRecord, record, isHidden: false);
        await ApproveAsync(await SubmitAsync(w));
        await DrainOutboxAsync();

        Assert.Empty(Sent());
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentNotFound, guardian.GetAsync(TestApi.Url($"{MyChild(w.Student)}/diagnosis")));
        await Suspending.LiftAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(guardian, PartShownKey));
        Assert.Empty(await ToldAsync(guardian, ToReadKey));
        await ViewAsync(guardian, w.Student);
        await GetAsync(guardian, MyDiagnosis(w.Student, w.Diagnosis));
    }

    [Fact]
    public async Task ShowingAPart_IsAnnouncedOnlyWhenTheGuardianSeesItNow_WithOneLinkADay_AndHidingNever()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid record = Id(Records(await PageAsync(w.Huda, w.Student))[0]);
        Guid file = await AttachFileAsync(w.Huda, record, "report.pdf");
        Submitted s = await SubmitAsync(w);
        await DrainOutboxAsync();
        Factory.Console.Clear();
        string ofRecords = $"/my-children/{w.Student}/diagnosis";
        string ofDiagnosis = $"{ofRecords}/{w.Diagnosis}";

        // Of a diagnosis that is not approved the guardian sees nothing.
        foreach ((string part, Guid id) in new[] { (OfDiagnosis, w.Diagnosis), (OfSection, s.Section) })
        {
            await HideAsync(w.Huda, part, id);
            await HideAsync(w.Huda, part, id, isHidden: false);
        }

        await AssertToldAsync();

        // The record around the file is still hidden, and hiding is never told.
        await HideAsync(w.Huda, OfRecord, record);
        await HideAsync(w.Huda, OfFile, file);
        await HideAsync(w.Huda, OfFile, file, isHidden: false);
        await AssertToldAsync();
        Assert.Empty(Sent());

        await HideAsync(w.Huda, OfRecord, record, isHidden: false);
        await AssertToldAsync(ofRecords);
        await HideAsync(w.Huda, OfRecord, record, isHidden: false);
        await AssertToldAsync(ofRecords);

        await HideAsync(w.Huda, OfFile, file);
        await HideAsync(w.Huda, OfFile, file, isHidden: false);
        await AssertToldAsync(ofRecords, ofRecords);

        // The approval of the same day shares the one link, and so does everything after it.
        await ApproveAsync(s);
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(guardian, ToReadKey));
        await HideAsync(w.Huda, OfSection, s.Section);
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        await HideAsync(w.Huda, OfSection, s.Section, isHidden: false);
        await AssertToldAsync(ofRecords, ofRecords);
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis, isHidden: false);
        await AssertToldAsync(ofRecords, ofRecords, ofDiagnosis);
        await HideAsync(w.Huda, OfSection, s.Section);
        await HideAsync(w.Huda, OfSection, s.Section, isHidden: false);
        await AssertToldAsync(ofRecords, ofRecords, ofDiagnosis, ofDiagnosis);
        Assert.Single(Sent());

        // Hidden again before the message goes out.
        await HideAsync(w.Huda, OfSection, s.Section);
        await HideAsync(w.Huda, OfSection, s.Section, isHidden: false);
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        await AssertToldAsync(ofRecords, ofRecords, ofDiagnosis, ofDiagnosis);

        async Task AssertToldAsync(params string[] links)
        {
            await DrainOutboxAsync();
            Assert.Equal(links.Order(StringComparer.Ordinal), (await ToldAsync(guardian, PartShownKey)).Select(n => Text(n, "link")!).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task ASignedSection_KeepsTheWordingOfTheRatingsItWasSignedWith_ForStaffAndGuardian_UntilItIsReturned()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Submitted s = await SubmitAsync(w);
        string signedWith = await MeaningsAsync(w.Huda);
        Assert.Equal("Partial help", WordingOf(await GetAsync(w.Huda, SectionUrl(s.Section))));

        await RewordAsync(w, "Some help");
        foreach (HttpClient reader in new[] { w.Huda, w.Mohamed })
        {
            Assert.Equal(signedWith, await MeaningsAsync(reader));
        }

        // A returned one reads what the catalog says now, and the next signature keeps that.
        Assert.Equal("Some help", WordingOf(await ReadAsync(TryReturnAsync(w.Huda, s.Section))));
        await RewordAsync(w, "A little help");
        Assert.Equal("A little help", WordingOf(await GetAsync(w.Mohamed, SectionUrl(s.Section))));
        await ReadAsync(TrySignWithAsync(w.Mohamed, s.Section, [Propose(s.Eye, "Monitor", 2), Propose(s.Words, "NoAction", 3), Propose(s.Name, "AddToIep", 1)]));
        await RewordAsync(w, "Help at times");
        await ApproveAsync(s);
        await RewordAsync(w, "Rarely help");

        JsonElement staff = await GetAsync(w.Huda, SectionUrl(s.Section));
        Assert.Equal("A little help", WordingOf(staff));
        JsonElement seen = Assert.Single(ListOf(await GetAsync(guardian, MyDiagnosis(w.Student, w.Diagnosis)), "sections"));
        Assert.Equal(staff.GetProperty("ratingMeanings").GetRawText(), seen.GetProperty("ratingMeanings").GetRawText());

        // The audit log says who signed it, not with which wording.
        JsonElement[] entries = await AuditAsync(w.Ahmed, "DiagnosisSection", s.Section);
        Assert.Contains(entries, e => Text(e, "userEmail") == ApiFactory.Mohamed);
        Assert.All(entries, e => AssertWithout(e, "Partial help", "A little help", "ratingMeanings"));

        async Task<string> MeaningsAsync(HttpClient reader) => (await GetAsync(reader, SectionUrl(s.Section))).GetProperty("ratingMeanings").GetRawText();
    }

    [Fact]
    public async Task ASectionSignedBeforeTheWordingWasKept_ReadsTheOneOfNow_ForStaffAndGuardian()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Submitted s = await SubmitAsync(w);
        await ApproveAsync(s);
        await Factory.ExecuteAsync("""update diagnosis.sections set "RatingMeanings" = null where "Id" = @section""", ("section", s.Section));

        await RewordAsync(w, "Some help");

        Assert.Equal("Some help", WordingOf(await GetAsync(w.Huda, SectionUrl(s.Section))));
        Assert.Equal("Some help", WordingOf(Assert.Single(ListOf(await GetAsync(guardian, MyDiagnosis(w.Student, w.Diagnosis)), "sections"))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASectionHiddenInTheLastApprovedDiagnosis_IsHiddenInTheReDiagnosisFromTheStart_UntilASupervisorShowsIt(bool byReferral)
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ReadAsync(TrySignAsync(w.Huda, Id(await PickAsync(w.Huda, w.Diagnosis, w.Entries.Psychology))));
        Submitted s = await SubmitAsync(w);
        await ApproveAsync(s);
        Assert.False(await HasHiddenSectionsAsync(w));
        await HideAsync(w.Huda, OfSection, s.Section);
        Assert.True(await HasHiddenSectionsAsync(w));
        await DrainOutboxAsync();
        Factory.Console.Clear();

        Guid started = byReferral ? await StartAsync(w.Layla, w.Student) : await StartAgainAsync(w.Layla, w.Student);

        JsonElement[] sections = SectionsOf(await GetAsync(w.Huda, DiagnosisUrl(started)));
        Assert.Equal([("PSYCH", false), ("SPEECH", true)], sections.Select(x => (Text(x.GetProperty("discipline"), "code"), Is(x, "isHiddenFromGuardian"))));
        Guid speech = Id(sections[1]);
        Assert.True(Is(await GetAsync(w.Huda, SectionUrl(speech)), "isHiddenFromGuardian"));

        // The one who started it hid it, and nobody is told.
        JsonElement entry = Assert.Single(await AuditAsync(w.Ahmed, "HiddenPart"), e => Text(e.GetProperty("newValues"), "SectionId") == speech.ToString());
        Assert.Equal(("Create", "layla@masara.test"), (Text(entry, "action"), Text(entry, "userEmail")));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(guardian, PartShownKey));
        Assert.Empty(Sent());

        await ApproveAgainAsync(w.Huda, started, w.World.Catalog.Developmental);
        Assert.Equal(["PSYCH"], await SeenAsync(started));
        await HideAsync(w.Huda, OfSection, speech, isHidden: false);
        Assert.Equal(["PSYCH", "SPEECH"], await SeenAsync(started));
        Assert.Equal(["PSYCH"], await SeenAsync(w.Diagnosis));

        async Task<string[]> SeenAsync(Guid diagnosis) =>
            [.. ListOf(await GetAsync(guardian, MyDiagnosis(w.Student, diagnosis)), "sections").Select(x => Text(x.GetProperty("discipline"), "code")!)];
    }

    [Fact]
    public async Task ADiagnosisThatWasHiddenAsAWhole_AndASectionThatWasShownAgain_HideNothingInTheReDiagnosis()
    {
        using SectionWorld w = await SectionWorldAsync();
        Submitted s = await SubmitAsync(w);
        await ApproveAsync(s);
        await HideAsync(w.Huda, OfSection, s.Section);
        await HideAsync(w.Huda, OfSection, s.Section, isHidden: false);
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        Assert.False(await HasHiddenSectionsAsync(w));

        JsonElement started = await GetAsync(w.Huda, DiagnosisUrl(await StartAgainAsync(w.Huda, w.Student)));

        Assert.False(Is(started, "isHiddenFromGuardian"));
        Assert.False(Is(Assert.Single(SectionsOf(started)), "isHiddenFromGuardian"));
    }

    private static async Task<bool> HasHiddenSectionsAsync(SectionWorld w) =>
        Is(await GetAsync(w.Huda, $"{Diagnosis}/students/{w.Student}/re-diagnosis-options"), "hasHiddenSections");

    private static async Task<Guid> StartAgainAsync(HttpClient supervisor, Guid student) =>
        Id(await SendAsync(supervisor, HttpMethod.Post, $"{Diagnosis}/students/{student}/re-diagnoses", new { useNewVersionOf = Array.Empty<Guid>() }, HttpStatusCode.Created));

    [Fact]
    public async Task WhoeverApprovesOrShows_IsNotToldOfItThemselves_AlsoAsTheChildsGuardian()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/parents",
            new { userId = await HudaIdAsync(), link = new { relation = "Mother", hasAccess = true } }, HttpStatusCode.Created);
        Submitted s = await SubmitAsync(w);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await ApproveAsync(s);
        await HideAsync(w.Huda, OfSection, s.Section);
        await HideAsync(w.Huda, OfSection, s.Section, isHidden: false);
        await DrainOutboxAsync();

        Assert.Single(await ToldAsync(father, ToReadKey));
        Assert.Single(await ToldAsync(father, PartShownKey));
        Assert.Empty(await ToldAsync(w.Huda, ToReadKey));
        Assert.Empty(await ToldAsync(w.Huda, PartShownKey));
        Assert.Contains("Sms to +9665******01", Assert.Single(Sent()), StringComparison.Ordinal);

        // Of what someone else shows she is told, as any guardian.
        await HideAsync(w.Layla, OfSection, s.Section);
        await HideAsync(w.Layla, OfSection, s.Section, isHidden: false);
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(w.Huda, PartShownKey));
        Assert.Equal(2, (await ToldAsync(father, PartShownKey)).Length);
    }

    [Fact]
    public async Task WhileADiagnosisIsHidden_TheGuardianIsNotToldThatItStarted_AndTheChoiceStands()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        JsonElement chosen = await ReadAsync(TryTellAsync());
        Assert.True(Is(chosen, "tellGuardian"));
        await DrainOutboxAsync();
        await AssertNotToldAsync();

        // Showing it does not make up for the message, and the choice is made once.
        await HideAsync(w.Huda, OfDiagnosis, w.Diagnosis, isHidden: false);
        await DrainOutboxAsync();
        await AssertNotToldAsync();
        await AssertRefusedAsync(HttpStatusCode.Conflict, "diagnosis.educational_diagnoses.guardian_already_told", TryTellAsync());

        Task<HttpResponseMessage> TryTellAsync() =>
            SendVersionedAsync(w.Huda, HttpMethod.Put, $"{DiagnosisUrl(w.Diagnosis)}/tell-guardian", new { tellGuardian = true }, null);

        async Task AssertNotToldAsync()
        {
            Assert.Empty(await ToldAsync(guardian, "diagnosis.educational_diagnosis_started"));
            Assert.Empty(Sent());
        }
    }

    /// <summary>A discipline that is offered to every student.</summary>
    private static async Task<Guid> DisciplineAsync(DiagnosisWorld w)
    {
        Guid discipline = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/disciplines",
            new { code = "PSYCH", nameAr = "علم النفس", nameEn = "Psychology" }, HttpStatusCode.Created));
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{discipline}", null, HttpStatusCode.NoContent);
        return discipline;
    }
}
