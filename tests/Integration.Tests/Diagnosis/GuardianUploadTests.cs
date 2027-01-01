using System.Net;
using System.Text.Json;
using Integration.Tests.Conversations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 69: a guardian uploads a medical report for their own child. It waits, and counts for nothing,
/// until a Supervisor accepts it as a file of a medical diagnosis.</summary>
public sealed class GuardianUploadTests(ApiFactory factory) : DiagnosisTestBase(factory)
{
    private static readonly byte[] Report = "%PDF-1.7 from home"u8.ToArray();

    [Fact]
    public async Task AGuardian_UploadsAReportForTheirChild_AndSeesThatItWaits()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Assert.Empty(await SentAsync(guardian, w.Student));

        JsonElement first = await UploadedAsync(guardian, w.Student, Report, "تقرير.pdf");
        JsonElement second = await UploadedAsync(guardian, w.Student, TestApi.Png, "scan.png");

        Assert.Equal("acceptedAt fileName id sizeBytes state uploadedAt",
            string.Join(' ', first.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
        Assert.Equal(("تقرير.pdf", 18L, "Waiting", JsonValueKind.Null),
            (Text(first, "fileName"), first.GetProperty("sizeBytes").GetInt64(), Text(first, "state"), first.GetProperty("acceptedAt").ValueKind));
        Assert.InRange(first.GetProperty("uploadedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));

        // The newest first.
        Assert.Equal([Id(second), Id(first)], (await SentAsync(guardian, w.Student)).Select(Id));
    }

    [Fact]
    public async Task ForAStudentWhoIsNotTheirChild_AGuardianNeitherUploadsNorLists()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient others = await GuardianAsync("0580000002");
        await UploadedAsync(others, other, Report);

        await AssertNotTheirChildAsync(guardian, other);
        await AssertNotTheirChildAsync(guardian, Guid.CreateVersion7());

        // Staff are nobody's guardian, whatever they may do for the student.
        using HttpClient sara = await SaraAsync();
        using HttpClient admin = await AdminAsync();
        foreach (HttpClient staff in new[] { w.Huda, w.Layla, w.Ahmed, sara, admin })
        {
            await AssertNotTheirChildAsync(staff, w.Student);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync(TestApi.Url(SentUrl(w.Student)))).StatusCode);
        Assert.Single(await SentAsync(others, other));
    }

    [Fact]
    public async Task TheChildIsTheirs_AsInTheMyChildrenArea_OnlyWithAccessAndWhileTheChildIsAtTheSchool()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid brother = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        Guid sister = await RegisterAsync(w.Ahmed, Riyadh, "1800000003");
        Guid mother = await CreateUserAsync(w.Ahmed, "mother", "teacher", Jeddah);
        foreach ((Guid student, bool hasAccess) in new[] { (w.Student, true), (sister, true), (brother, false) })
        {
            await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{student}/parents",
                new { userId = mother, link = new { relation = "Mother", hasAccess } }, HttpStatusCode.Created);
        }

        using HttpClient client = await SignInNewUserAsync("mother", Jeddah);
        await UploadedAsync(client, w.Student, Report);
        await AssertNotTheirChildAsync(client, brother);

        // What one guardian sent is not shown to another one of the same child.
        using HttpClient father = await GuardianAsync(SalemsPhone);
        Assert.Empty(await SentAsync(father, w.Student));

        await SendAsync(w.Ahmed, HttpMethod.Put, $"{Students}/{w.Student}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);
        await SendAsync(client, HttpMethod.Get, $"{Students}/my-children/{w.Student}", null, HttpStatusCode.NotFound);
        await AssertNotTheirChildAsync(client, w.Student);
        await UploadedAsync(client, sister, Report);
    }

    [Fact]
    public async Task OnlyAPdfJpgOrPngOfAtMostTenMegabytes_IsTaken_ByItsContent()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        byte[] jpg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

        // The name says something else each time.
        await UploadedAsync(guardian, w.Student, jpg, "scan.txt");
        await UploadedAsync(guardian, w.Student, TestApi.Png, "scan.pdf");
        await UploadedAsync(guardian, w.Student, TestFile.Pdf(10_485_760).Content, "scan");

        foreach ((byte[] content, string name) in new[]
        {
            ("plain text"u8.ToArray(), "report.pdf"), ("MZ\x90\0\x03\0\0\0"u8.ToArray(), "report.pdf"), ("RIFF\0\0\0\0WEBP"u8.ToArray(), "scan.webp"),
            (Workbook(), "centre.xlsx"),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_files.file_type", guardian.UploadAsync(SentUrl(w.Student), content, name));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_files.file_too_large",
            guardian.UploadAsync(SentUrl(w.Student), TestFile.Pdf(10_485_761).Content));
        await AssertInvalidAsync(guardian.UploadAsync(SentUrl(w.Student), []), "file");
        await AssertInvalidAsync(guardian.PostAsync(TestApi.Url(SentUrl(w.Student)), new MultipartFormDataContent { { new StringContent("no file"), "note" } }), "file");

        Assert.Equal([10_485_760L, 33L, 7L], (await SentAsync(guardian, w.Student)).Select(u => u.GetProperty("sizeBytes").GetInt64()));
    }

    [Fact]
    public async Task ASupervisorOfTheBranch_SeesTheWaitingUploads_AndOpensThem_OnlyWhenTheOpeningCanBeLogged()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid first = Id(await UploadedAsync(guardian, w.Student, Report, "تقرير.pdf"));
        Guid second = Id(await UploadedAsync(guardian, w.Student, TestApi.Png, "scan.png"));

        foreach (HttpClient supervisor in new[] { w.Huda, w.Layla })
        {
            JsonElement[] waiting = await WaitingAsync(supervisor, w.Student);
            Assert.Equal([first, second], waiting.Select(Id));
            Assert.Equal("contentType fileName id sizeBytes uploadedAt uploadedBy version",
                string.Join(' ', waiting[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
            Assert.Equal(("تقرير.pdf", "application/pdf", 18L),
                (Text(waiting[0], "fileName"), Text(waiting[0], "contentType"), waiting[0].GetProperty("sizeBytes").GetInt64()));
            Assert.Equal(await GuardianIdAsync(), Id(waiting[0].GetProperty("uploadedBy")));
            Assert.InRange(waiting[0].GetProperty("uploadedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
            Assert.True((await PageAsync(supervisor, w.Student)).GetProperty("canAcceptUploads").GetBoolean());

            HttpResponseMessage opened = await supervisor.GetAsync(TestApi.Url(UploadUrl(first)));
            Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
            Assert.Equal(Report, await opened.Content.ReadAsByteArrayAsync());
            Assert.Equal("application/pdf", opened.Content.Headers.ContentType!.MediaType);
            Assert.Equal("تقرير.pdf", opened.Content.Headers.ContentDisposition!.FileNameStar);
            Assert.True(opened.Headers.CacheControl is { Private: true, NoCache: true });
            Assert.Equal("nosniff", Assert.Single(opened.Headers.GetValues("X-Content-Type-Options")));
        }

        // Without its log entry the file is not served.
        await WhileNoRowCanBeAddedAsync("medical_file_openings", async () =>
        {
            HttpResponseMessage failed = await w.Huda.GetAsync(TestApi.Url(UploadUrl(first)));
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.DoesNotContain("%PDF", await failed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AWaitingUpload_CountsForNothing()
    {
        using DiagnosisWorld w = await WorldAsync();
        await LinkToAutismAsync(w);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        // With no medical diagnosis at all.
        Guid upload = Id(await UploadedAsync(guardian, w.Student, Report));
        Assert.Empty(Records(await PageAsync(w.Huda, w.Student)));
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));
        Assert.Empty(await RequiredAsync(w.Huda, w.Student));
        Assert.Empty(await OfferedAsync(w.Huda, w.Student));

        // With one that waits for its report.
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.HearingLoss });
        await UploadedAsync(guardian, w.Student, Report);
        JsonElement record = Assert.Single(Records(await PageAsync(w.Huda, w.Student)));
        Assert.Equal("Missing", Text(record, "report"));
        Assert.Empty(Files(record));
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));
        Assert.Empty(await RequiredAsync(w.Huda, w.Student));
        Assert.Empty(await OfferedAsync(w.Huda, w.Student));

        // It is not a medical file, not even for the one who may open it.
        foreach (string url in new[] { FileUrl(upload), $"{FileUrl(upload)}/openings" })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_files.not_found", w.Huda.GetAsync(TestApi.Url(url)));
        }
    }

    [Fact]
    public async Task OnlyASupervisorOfTheStudent_SeesOpensAndAccepts_AReaderIsRefused_AndForEveryoneElseItDoesNotExist()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid upload = Id(await UploadedAsync(guardian, w.Student, Report));
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", "teacher", Riyadh);
        using HttpClient other = await StaffAsync(w.Ahmed, "other", "teacher", Riyadh);
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient admin = await AdminAsync();
        await JoinCareTeamAsync(w, ApiFactory.Mohamed);
        await JoinCareTeamAsync(w, "teacher@masara.test");
        var body = new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } };

        foreach (HttpClient reader in new[] { mohamed, teacher, sara, nora, w.Ahmed })
        {
            Assert.False((await PageAsync(reader, w.Student)).GetProperty("canAcceptUploads").GetBoolean());
            foreach (Task<HttpResponseMessage> request in new[]
            {
                reader.GetAsync(TestApi.Url(WaitingUrl(w.Student))), reader.GetAsync(TestApi.Url(UploadUrl(upload))), AcceptAsync(reader, upload, body),
            })
            {
                await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.medical_diagnoses.supervisor_only", request);
            }
        }

        foreach (HttpClient outsider in new[] { w.Omar, other, admin, guardian })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.students.not_found", outsider.GetAsync(TestApi.Url(WaitingUrl(w.Student))));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoUpload, outsider.GetAsync(TestApi.Url(UploadUrl(upload))));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoUpload, AcceptAsync(outsider, upload, body));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync(TestApi.Url(UploadUrl(upload)))).StatusCode);
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoUpload, w.Huda.GetAsync(TestApi.Url(UploadUrl(Guid.CreateVersion7()))));

        // It still waits, and moves with the student to the Supervisor of the new branch.
        Assert.Equal(upload, Id(Assert.Single(await WaitingAsync(w.Huda, w.Student))));
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        Assert.Equal(upload, Id(Assert.Single(await WaitingAsync(w.Omar, w.Student))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoUpload, AcceptAsync(w.Huda, upload, body));
    }

    [Fact]
    public async Task AcceptedOnAMedicalDiagnosisOfTheStudent_ItIsAFileOfIt_ThatShowsWhoSentAndWhoAcceptedIt()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        JsonElement sent = await UploadedAsync(guardian, w.Student, Report, "تقرير.pdf");
        await UploadedAsync(guardian, w.Student, TestApi.Png, "scan.png");
        JsonElement waiting = (await WaitingAsync(w.Huda, w.Student))[0];
        foreach (HttpClient supervisor in new[] { w.Huda, w.Layla })
        {
            Assert.Equal(HttpStatusCode.OK, (await supervisor.GetAsync(TestApi.Url(UploadUrl(Id(sent))))).StatusCode);
        }

        JsonElement answer = await AcceptedAsync(w.Huda, waiting, new { kind = "Report", medicalDiagnosisId = Id(record) });

        JsonElement shown = Assert.Single(Records(await PageAsync(w.Huda, w.Student)));
        Assert.Equal((Id(record), "OnFile"), (Id(shown), Text(shown, "report")));
        Assert.Equal(shown.GetRawText(), answer.GetRawText());
        JsonElement file = Assert.Single(Files(shown));
        Assert.Equal(("Report", "تقرير.pdf", "application/pdf", 18L, "huda"),
            (Text(file, "kind"), Text(file, "fileName"), Text(file, "contentType"), file.GetProperty("sizeBytes").GetInt64(),
                Text(file.GetProperty("attachedBy"), "fullName")));
        JsonElement from = file.GetProperty("guardianUpload");
        Assert.Equal("acceptedAt acceptedBy uploadedAt uploadedBy",
            string.Join(' ', from.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
        Assert.Equal((await GuardianIdAsync(), "huda"), (Id(from.GetProperty("uploadedBy")), Text(from.GetProperty("acceptedBy"), "fullName")));
        Assert.Equal(waiting.GetProperty("uploadedAt").GetDateTimeOffset(), from.GetProperty("uploadedAt").GetDateTimeOffset());
        Assert.Equal(file.GetProperty("attachedAt").GetDateTimeOffset(), from.GetProperty("acceptedAt").GetDateTimeOffset());
        Assert.False(await IsReportMissingAsync(w.Huda, w.Student));

        // It waits no more, and the guardian is shown that it was accepted. The other one still waits.
        Assert.Equal("scan.png", Text(Assert.Single(await WaitingAsync(w.Huda, w.Student)), "fileName"));
        JsonElement[] mine = await SentAsync(guardian, w.Student);
        Assert.Equal(["Waiting", "Accepted"], mine.Select(u => Text(u, "state")));
        Assert.Equal(from.GetProperty("acceptedAt").GetDateTimeOffset(), mine[1].GetProperty("acceptedAt").GetDateTimeOffset());

        // The openings from the time it waited are in the log of the file, with the later ones.
        Assert.Equal(["layla", "huda"], (await OpeningsAsync(w.Huda, Id(file))).Select(o => Text(o.GetProperty("openedBy"), "fullName")));
        Assert.Equal(Report, await (await OpenAsync(w.Huda, Id(file))).Content.ReadAsByteArrayAsync());
        Assert.Equal(["huda", "layla", "huda"], (await OpeningsAsync(w.Huda, Id(file))).Select(o => Text(o.GetProperty("openedBy"), "fullName")));

        // A file staff attached came from nobody else.
        using MultipartFormDataContent form = new() { { new StringContent("Other"), "kind" }, { new ByteArrayContent(Report), "file", "other.pdf" } };
        JsonElement attached = await (await w.Huda.PostAsync(TestApi.Url($"{Diagnosis}/medical-diagnoses/{Id(record)}/files"), form)).ReadAsync<JsonElement>();
        Assert.Equal(["Object", "Null"], Files(attached).Select(f => f.GetProperty("guardianUpload").ValueKind.ToString()));
        Assert.Empty(await OpeningsAsync(w.Huda, Id(Files(attached)[1])));
    }

    [Fact]
    public async Task AcceptedOnANewMedicalDiagnosis_TheRecordIsTheSupervisors_AndCountsFromThen()
    {
        using DiagnosisWorld w = await WorldAsync();
        await LinkToAutismAsync(w);
        Guid inJeddah = await RegisterAsync(w.Ahmed, Jeddah, "1800000002");
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient other = await GuardianAsync("0580000002");
        await UploadedAsync(guardian, w.Student, Report);
        await UploadedAsync(other, inJeddah, Report);

        // The Head Supervisor does it for a student of any branch.
        foreach ((HttpClient supervisor, string name, Guid student) in new[] { (w.Huda, "huda", w.Student), (w.Layla, "layla", inJeddah) })
        {
            await AcceptedAsync(supervisor, Assert.Single(await WaitingAsync(supervisor, student)), new
            {
                kind = "Report",
                newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism, subtypeCode = "CLASSIC", severity = "Severe", reportDate = "2026-01-05", bodyName = " مركز " },
            });

            JsonElement record = Assert.Single(Records(await PageAsync(supervisor, student)));
            Assert.Equal(("ASD", "CLASSIC", "Severe", "2026-01-05", "مركز", "Current", "OnFile"),
                (Text(record.GetProperty("diagnosis"), "code"), Text(record.GetProperty("subtype"), "code"), Text(record, "severity"),
                    Text(record, "reportDate"), Text(record, "bodyName"), Text(record, "state"), Text(record, "report")));
            Assert.Equal(name, Text(record.GetProperty("enteredBy"), "fullName"));
            Assert.Equal(name, Text(Assert.Single(Files(record)).GetProperty("attachedBy"), "fullName"));
            Assert.Empty(await WaitingAsync(supervisor, student));
            Assert.False(await IsReportMissingAsync(supervisor, student));
            Assert.Equal(["AUTISM"], await RequiredAsync(supervisor, student));
            Assert.Equal(["SPEECH"], await OfferedAsync(supervisor, student));
        }
    }

    [Fact]
    public async Task ItIsAcceptedAsAnyKind_OnARecordInEitherState_AndOnlyAReportEndsTheMissingReport()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        await MarkAsync(w.Huda, record);

        foreach ((string kind, string report) in new[] { ("Audiogram", "Missing"), ("AssessmentReport", "Missing"), ("Report", "OnFile") })
        {
            await UploadedAsync(guardian, w.Student, Report);
            JsonElement answer = await AcceptedAsync(w.Huda, Assert.Single(await WaitingAsync(w.Huda, w.Student)), new { kind, medicalDiagnosisId = Id(record) });
            Assert.Equal((report, "NoLongerApplies", kind), (Text(answer, "report"), Text(answer, "state"), Text(Files(answer)[^1], "kind")));
        }
    }

    [Fact]
    public async Task AnAcceptance_NamesAKindAndExactlyOneRecord_AndANewRecordIsCheckedLikeAnyOther()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        JsonElement others = await AddAsync(w.Huda, other, new { diagnosisId = w.Catalog.Autism });
        JsonElement own = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Adhd });
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await UploadedAsync(guardian, w.Student, Report);
        JsonElement waiting = Assert.Single(await WaitingAsync(w.Huda, w.Student));
        Task<HttpResponseMessage> TryAsync(object body) => AcceptAsync(w.Huda, Id(waiting), body, Version(waiting));
        Task<HttpResponseMessage> TryNewAsync(object newMedicalDiagnosis) => TryAsync(new { kind = "Report", newMedicalDiagnosis });

        foreach (string? kind in new[] { null, "", "Invoice", "report", "0" })
        {
            await AssertInvalidAsync(TryAsync(new { kind, medicalDiagnosisId = Id(own) }), "kind");
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.report_uploads.choose_record", TryAsync(new { kind = "Report" }));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.report_uploads.choose_record",
            TryAsync(new { kind = "Report", medicalDiagnosisId = Id(own), newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } }));
        foreach (Guid notHis in new[] { Id(others), Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_diagnoses.not_found", TryAsync(new { kind = "Report", medicalDiagnosisId = notHis }));
        }

        Guid diagnosisId = w.Catalog.Autism;
        string longText = new('x', 4001);
        string tomorrow = DateTimeOffset.UtcNow.AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        foreach ((string field, object input) in new (string, object)[]
        {
            ("diagnosisId", new { notes = "x" }), ("severity", new { diagnosisId, severity = "Bad" }), ("reportCode", new { diagnosisId, reportCode = longText }),
            ("diagnosedOn", new { diagnosisId, diagnosedOn = tomorrow }), ("bodyType", new { diagnosisId, bodyType = "Bad" }),
            ("bodyName", new { diagnosisId, bodyName = longText }), ("professionalName", new { diagnosisId, professionalName = longText }),
            ("reportNumber", new { diagnosisId, reportNumber = longText }), ("reportDate", new { diagnosisId, reportDate = tomorrow }),
            ("recommendations", new { diagnosisId, recommendations = longText }), ("notes", new { diagnosisId, notes = longText }),
        })
        {
            await AssertInvalidAsync(TryNewAsync(input), $"newMedicalDiagnosis.{field}");
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_diagnoses.diagnosis_not_offered", TryNewAsync(new { diagnosisId = w.Catalog.Sensory }));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_diagnoses.subtype_not_of_diagnosis",
            TryNewAsync(new { diagnosisId, subtypeCode = "CONDUCTIVE" }));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "common.concurrency_conflict",
            AcceptAsync(w.Huda, Id(waiting), new { kind = "Report", medicalDiagnosisId = Id(own) }, Version(waiting) + 1));

        // None of it changed anything.
        Assert.Equal(waiting.GetRawText(), Assert.Single(await WaitingAsync(w.Huda, w.Student)).GetRawText());
        Assert.Empty(Files(Assert.Single(Records(await PageAsync(w.Huda, w.Student)))));
        Assert.Empty(Files(Assert.Single(Records(await PageAsync(w.Huda, other)))));
    }

    [Fact]
    public async Task AnUploadIsAcceptedOnce_AlsoWhenTwoSupervisorsAcceptItAtOnce()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await UploadedAsync(guardian, w.Student, Report);
        await UploadedAsync(guardian, w.Student, Report);
        JsonElement[] waiting = await WaitingAsync(w.Huda, w.Student);
        object body = new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } };
        const string already = "diagnosis.report_uploads.already_accepted";

        // The other acceptance is held just before its commit, so this one passes the check and waits for it.
        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            """update diagnosis.guardian_uploads set "AcceptedBy" = "UploadedBy", "AcceptedAt" = now() where "Id" = @upload""",
            [("upload", Id(waiting[0]))], () => AcceptAsync(w.Huda, Id(waiting[0]), body, Version(waiting[0])));
        await AssertRefusedAsync(HttpStatusCode.Conflict, already, Task.FromResult(late));
        Assert.Empty(Records(await PageAsync(w.Huda, w.Student)));

        HttpResponseMessage[] both = await Task.WhenAll(
            AcceptAsync(w.Huda, Id(waiting[1]), body, Version(waiting[1])), AcceptAsync(w.Layla, Id(waiting[1]), body, Version(waiting[1])));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], both.Select(r => r.StatusCode).Order());
        await AssertRefusedAsync(HttpStatusCode.Conflict, already, Task.FromResult(both.Single(r => r.StatusCode == HttpStatusCode.Conflict)));

        // Later too, with any version.
        await AssertRefusedAsync(HttpStatusCode.Conflict, already, AcceptAsync(w.Layla, Id(waiting[1]), body, Version(waiting[1])));
        await AssertRefusedAsync(HttpStatusCode.Conflict, already, AcceptAsync(w.Layla, Id(waiting[1]), body));
        Assert.Single(Files(Assert.Single(Records(await PageAsync(w.Huda, w.Student)))));

        // The guardian is told of the one acceptance, not of the refused ones.
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(guardian, AcceptedKey));
    }

    [Fact]
    public async Task TheAcceptance_IsAllOrNothing_AndTheFileIsStoredOnce()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        // A host on the same database with a storage of its own, so that its files can be counted.
        DirectoryInfo root = Directory.CreateTempSubdirectory("masara-guardian-uploads-");
        try
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("Files:Local:Root", root.FullName));
            using HttpClient huda = host.CreateClient();
            huda.DefaultRequestHeaders.Authorization = w.Huda.DefaultRequestHeaders.Authorization;
            using HttpClient father = host.CreateClient();
            father.DefaultRequestHeaders.Authorization = guardian.DefaultRequestHeaders.Authorization;
            await UploadedAsync(father, w.Student, Report);
            JsonElement waiting = Assert.Single(await WaitingAsync(huda, w.Student));
            object body = new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } };

            // An upload that cannot be saved leaves no file behind.
            await WhileNoRowCanBeAddedAsync("guardian_uploads", async () =>
                Assert.Equal(HttpStatusCode.InternalServerError, (await father.UploadAsync(SentUrl(w.Student), Report)).StatusCode));
            await WhileNoRowCanBeAddedAsync("medical_files", async () =>
                Assert.Equal(HttpStatusCode.InternalServerError, (await AcceptAsync(huda, Id(waiting), body)).StatusCode));
            Assert.Empty(Records(await PageAsync(huda, w.Student)));
            Assert.Equal(waiting.GetRawText(), Assert.Single(await WaitingAsync(huda, w.Student)).GetRawText());

            JsonElement file = Assert.Single(Files(await AcceptedAsync(huda, waiting, body)));

            Assert.Single(root.GetFiles("*", SearchOption.AllDirectories));
            Assert.Equal(Report, await (await OpenAsync(huda, Id(file))).Content.ReadAsByteArrayAsync());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TheSupervisorsOfTheBranch_AreToldThatAReportWaits_InTheAppOnly()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient faisal = await StaffAsync(w.Ahmed, "faisal", Supervisor, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await UploadedAsync(guardian, w.Student, Report, "autism.pdf");
        await DrainOutboxAsync();

        foreach (HttpClient supervisor in new[] { w.Huda, faisal })
        {
            JsonElement told = Assert.Single(await ToldAsync(supervisor, UploadedKey));
            Assert.Equal("رفع ولي أمر الطالب \u2068سالم خالد محمد التجريبي\u2069 تقريراً، وهو بانتظار قبولكم.", Text(told, "bodyAr"));
            Assert.Matches("^A guardian of .+ uploaded a report\\. It waits for you to accept it\\.$", Text(told, "bodyEn"));
            Assert.Equal($"/diagnosis/students/{w.Student}", Text(told, "link"));
            Assert.DoesNotContain("autism", told.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }

        foreach (HttpClient other in new[] { w.Omar, w.Layla, w.Ahmed, guardian })
        {
            Assert.Empty(await ToldAsync(other, UploadedKey));
        }

        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains("[notifications:console]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASupervisorWhoUploadsAReportForTheirOwnChild_IsNotToldOfIt()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient faisal = await StaffAsync(w.Ahmed, "faisal", Supervisor, Riyadh);
        await LinkAsMotherAsync(w, await Factory.UserIdAsync("faisal@masara.test"));

        await UploadedAsync(faisal, w.Student, Report);
        await DrainOutboxAsync();

        Assert.Single(await ToldAsync(w.Huda, UploadedKey));
        Assert.Empty(await ToldAsync(faisal, UploadedKey));
    }

    [Fact]
    public async Task TheGuardianWhoUploaded_IsToldOfTheAcceptance_AndOutsideTheAppByTheLinkOnly()
    {
        using DiagnosisWorld w = await WorldAsync();
        await LinkAsMotherAsync(w, await CreateUserAsync(w.Ahmed, "mother", "teacher", Jeddah));
        using HttpClient mother = await SignInNewUserAsync("mother", Jeddah);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await UploadedAsync(guardian, w.Student, Report, "autism.pdf");
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(guardian, AcceptedKey));
        Factory.Console.Clear();

        await AcceptedAsync(w.Huda, Assert.Single(await WaitingAsync(w.Huda, w.Student)),
            new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } });
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await ToldAsync(guardian, AcceptedKey));
        string link = $"/my-children/{w.Student}";
        Assert.Equal("قبلت المدرسة التقرير الذي رفعتموه للطالب \u2068سالم خالد محمد التجريبي\u2069.", Text(told, "bodyAr"));
        Assert.Matches("^The school accepted the report you uploaded for .+\\.$", Text(told, "bodyEn"));
        Assert.Equal(link, Text(told, "link"));
        Assert.DoesNotContain("autism", told.GetRawText(), StringComparison.OrdinalIgnoreCase);

        string line = Assert.Single(Factory.Console.Lines);
        Assert.Contains("Sms to +9665******01", line, StringComparison.Ordinal);
        Assert.EndsWith($"| مسارة | http://localhost:4200{link}", line.TrimEnd(), StringComparison.Ordinal);

        foreach (HttpClient other in new[] { mother, w.Huda, w.Layla })
        {
            Assert.Empty(await ToldAsync(other, AcceptedKey));
        }
    }

    [Fact]
    public async Task FiveReportsAcceptedOnOneDay_AreFiveMessagesInTheApp_AndOneLinkOutsideIt_WhichTheStartOfADiagnosisSharesToo()
    {
        const string startedKey = "diagnosis.educational_diagnosis_started";
        MoveTo(1, 10);
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        for (int i = 0; i < 6; i++)
        {
            await UploadedAsync(guardian, w.Student, Report);
        }

        await DrainOutboxAsync();
        Factory.Console.Clear();

        foreach (JsonElement waiting in (await WaitingAsync(w.Huda, w.Student)).Take(5))
        {
            await AcceptOneAsync(w.Huda, waiting);
        }

        Assert.Equal(5, (await ToldAsync(guardian, AcceptedKey)).Length);
        Assert.Single(Factory.Console.Lines);

        // 01:00 of the next day in Riyadh, when it is still the same day in UTC: one link again, whichever message comes first.
        MoveTo(1, 1);
        using HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        Guid diagnosis = await StartAsync(huda, w.Student);
        await SendAsync(huda, HttpMethod.Put, $"{DiagnosisUrl(diagnosis)}/tell-guardian", new { tellGuardian = true }, HttpStatusCode.OK);
        await DrainOutboxAsync();
        Assert.Equal(2, Factory.Console.Lines.Count);
        await AcceptOneAsync(huda, Assert.Single(await WaitingAsync(huda, w.Student)));
        Assert.Equal(2, Factory.Console.Lines.Count);

        using HttpClient later = await GuardianAsync(SalemsPhone);
        Assert.Equal((6, 1), ((await ToldAsync(later, AcceptedKey)).Length, (await ToldAsync(later, startedKey)).Length));

        async Task AcceptOneAsync(HttpClient supervisor, JsonElement waiting)
        {
            await AcceptedAsync(supervisor, waiting, new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } });
            await DrainOutboxAsync();
        }
    }

    [Fact]
    public async Task AGuardianWhoNoLongerHasAccessToTheChild_IsNotToldOfTheAcceptance()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid motherId = await CreateUserAsync(w.Ahmed, "mother", "teacher", Jeddah);
        await LinkAsMotherAsync(w, motherId);
        using HttpClient mother = await SignInNewUserAsync("mother", Jeddah);
        await UploadedAsync(mother, w.Student, Report);
        await SendAsync(w.Ahmed, HttpMethod.Put, $"{Students}/{w.Student}/parents/{motherId}",
            new { link = new { relation = "Mother", hasAccess = false } }, HttpStatusCode.OK);

        await AcceptedAsync(w.Huda, Assert.Single(await WaitingAsync(w.Huda, w.Student)),
            new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } });
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(mother, AcceptedKey));
    }

    [Fact]
    public async Task TheAuditLog_NamesWhoUploadedAndWhoAccepted_WithoutTheFileNameOrTheStorageKey()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Guid upload = Id(await UploadedAsync(guardian, w.Student, Report, "SECRET-NAME.pdf"));
        Guid file = Id(Assert.Single(Files(await AcceptedAsync(w.Huda, Assert.Single(await WaitingAsync(w.Huda, w.Student)),
            new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } }))));
        Guid guardianId = await GuardianIdAsync();
        Guid hudaId = await Factory.UserIdAsync("huda@masara.test");
        string key = await Factory.ScalarAsync<string>($"select \"StorageKey\" from diagnosis.guardian_uploads where \"Id\" = '{upload}'");

        JsonElement[] ofUpload = await AuditAsync(w.Ahmed, "GuardianUpload", upload);
        JsonElement[] ofFile = await AuditAsync(w.Ahmed, "MedicalFile", file);

        Assert.Equal([("Create", guardianId), ("Update", hudaId)],
            ofUpload.OrderBy(e => Text(e, "action"), StringComparer.Ordinal).Select(e => (Text(e, "action")!, e.GetProperty("userId").GetGuid())));
        Assert.Equal(("Create", hudaId), (Text(Assert.Single(ofFile), "action"), ofFile[0].GetProperty("userId").GetGuid()));
        Assert.All(ofUpload.Concat(ofFile), entry =>
            Assert.All(new[] { "SECRET-NAME", key }, hidden => Assert.DoesNotContain(hidden, entry.GetRawText(), StringComparison.Ordinal)));
    }

    private const string UploadedKey = "diagnosis.report_uploaded";
    private const string AcceptedKey = "diagnosis.report_upload_accepted";

    private static Task LinkAsMotherAsync(DiagnosisWorld w, Guid userId) =>
        SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/parents",
            new { userId, link = new { relation = "Mother", hasAccess = true } }, HttpStatusCode.Created);

    private static Task<JsonElement> AcceptedAsync(HttpClient supervisor, JsonElement waiting, object body) =>
        ReadAsync(AcceptAsync(supervisor, Id(waiting), body, Version(waiting)));

    private const string NoUpload = "diagnosis.report_uploads.not_found";

    private static string WaitingUrl(Guid student) => $"{Diagnosis}/students/{student}/report-uploads";

    private static string UploadUrl(Guid upload) => $"{Diagnosis}/report-uploads/{upload}/file";

    private static async Task<JsonElement[]> WaitingAsync(HttpClient supervisor, Guid student) =>
        [.. (await SendAsync(supervisor, HttpMethod.Get, WaitingUrl(student), null, HttpStatusCode.OK)).EnumerateArray()];

    private static Task<HttpResponseMessage> AcceptAsync(HttpClient client, Guid upload, object body, uint? version = null) =>
        SendVersionedAsync(client, HttpMethod.Post, $"{Diagnosis}/report-uploads/{upload}/accept", body, version);

    /// <summary>The guardian Salem is registered with.</summary>
    private Task<Guid> GuardianIdAsync() => Factory.ScalarAsync<Guid>("select \"Id\" from identity.users where \"NormalizedPhone\" = '+966580000001'");

    /// <summary>Autism requires the specialization AUTISM, and is offered the discipline SPEECH.</summary>
    private static async Task LinkToAutismAsync(DiagnosisWorld w)
    {
        foreach ((string list, string code) in new[] { ("specializations", "AUTISM"), ("disciplines", "SPEECH") })
        {
            Guid entry = Id(await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/{list}", new { code, nameAr = code, nameEn = code }, HttpStatusCode.Created));
            await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-diagnoses/{w.Catalog.Autism}/links/{entry}", null, HttpStatusCode.OK);
        }
    }

    /// <summary>The specializations the student's care team needs, by code.</summary>
    private static async Task<string[]> RequiredAsync(HttpClient client, Guid student) =>
        [.. (await SendAsync(client, HttpMethod.Get, $"{Diagnosis}/students/{student}/care-team", null, HttpStatusCode.OK))
            .GetProperty("requiredSpecializations").EnumerateArray().Select(r => Text(r.GetProperty("specialization"), "code")!)];

    /// <summary>The disciplines the catalog offers for the Current medical diagnoses on the student's page, by code.</summary>
    private static async Task<string[]> OfferedAsync(HttpClient client, Guid student)
    {
        IEnumerable<string> diagnoses = Records(await PageAsync(client, student)).Where(r => Text(r, "state") == "Current")
            .Select(r => $"diagnoses={Id(r.GetProperty("diagnosis"))}");
        return [.. (await SendAsync(client, HttpMethod.Get, $"{Catalog}/offer/disciplines?{string.Join('&', diagnoses)}", null, HttpStatusCode.OK))
            .EnumerateArray().Select(e => Text(e, "code")!)];
    }

    private static string SentUrl(Guid student) => $"{Diagnosis}/my-children/{student}/report-uploads";

    private static async Task<JsonElement[]> SentAsync(HttpClient guardian, Guid student) =>
        [.. (await SendAsync(guardian, HttpMethod.Get, SentUrl(student), null, HttpStatusCode.OK)).EnumerateArray()];

    private static Task<JsonElement> UploadedAsync(HttpClient guardian, Guid student, byte[] content, string fileName = "report.pdf") =>
        ReadAsync(guardian.UploadAsync(SentUrl(student), content, fileName), HttpStatusCode.Created);

    private static async Task AssertNotTheirChildAsync(HttpClient client, Guid student)
    {
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.students.not_found", client.GetAsync(TestApi.Url(SentUrl(student))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.students.not_found", client.UploadAsync(SentUrl(student), Report));
    }
}
