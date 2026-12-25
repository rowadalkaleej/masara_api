using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using BuildingBlocks.Files;
using BuildingBlocks.Jobs;
using Integration.Tests.Conversations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 68: the files of a medical diagnosis, who opens them, and the report that is still missing.</summary>
public sealed class MedicalFileTests(ApiFactory factory) : DiagnosisTestBase(factory)
{
    private static readonly byte[] Pdf = "%PDF-1.7 made up"u8.ToArray();

    [Fact]
    public async Task ASupervisor_AttachesSeveralFilesToOneMedicalDiagnosis_EachWithItsKind()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });

        await AttachAsync(w.Huda, record, "Report", Pdf, "تقرير.pdf");
        JsonElement answer = await AttachAsync(w.Huda, record, "Audiogram", TestApi.Png, "hearing.png");

        JsonElement[] files = Files(Assert.Single(Records(await PageAsync(w.Huda, w.Student))));
        Assert.Equal(["Report", "Audiogram"], files.Select(f => Text(f, "kind")));
        Assert.Equal(["تقرير.pdf", "hearing.png"], files.Select(f => Text(f, "fileName")));
        Assert.Equal(["application/pdf", "image/png"], files.Select(f => Text(f, "contentType")));
        Assert.Equal([16L, 33L], files.Select(f => f.GetProperty("sizeBytes").GetInt64()));
        Assert.All(files, f => Assert.Equal("huda", Text(f.GetProperty("attachedBy"), "fullName")));
        Assert.All(files, f => Assert.InRange(
            f.GetProperty("attachedAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.Equal(Id(record), Id(answer));
        Assert.Equal(files.Select(Id), Files(answer).Select(Id));
    }

    [Fact]
    public async Task EveryKindOfTheTicketIsAccepted_AndAFileWithoutAKindOrWithAnotherOneIsRefused()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        string[] kinds = ["Report", "AssessmentReport", "ScoreSheet", "Audiogram", "EyeReport", "GeneticTest", "Translation", "Other"];

        foreach (string kind in kinds)
        {
            await AttachAsync(w.Huda, record, kind, Pdf);
        }

        foreach (string? kind in new[] { null, "", "Invoice", "report", "0" })
        {
            await AssertInvalidAsync("kind", PostFileAsync(w.Huda, record, kind, Pdf));
        }

        await AssertInvalidAsync("file", PostFileAsync(w.Huda, record, "Report", null));
        await AssertInvalidAsync("file", PostFileAsync(w.Huda, record, "Report", []));
        Assert.Equal(kinds, Files(Assert.Single(Records(await PageAsync(w.Huda, w.Student)))).Select(f => Text(f, "kind")));
    }

    [Fact]
    public async Task PdfJpgAndPngAreAccepted_ByTheirContent_AndAnyOtherTypeIsRefused()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        byte[] jpg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

        // The name says something else each time.
        await AttachAsync(w.Huda, record, "Report", Pdf, "scan.txt");
        await AttachAsync(w.Huda, record, "Report", jpg, "scan.pdf");
        JsonElement answer = await AttachAsync(w.Huda, record, "Report", TestApi.Png, "scan");
        Assert.Equal(["application/pdf", "image/jpeg", "image/png"], Files(answer).Select(f => Text(f, "contentType")));

        foreach ((byte[] content, string name) in new[]
        {
            ("plain text"u8.ToArray(), "report.pdf"), ("MZ\x90\0\x03\0\0\0"u8.ToArray(), "report.pdf"), ("RIFF\0\0\0\0WEBP"u8.ToArray(), "scan.webp"),
            ("<html><script>alert(1)</script></html>"u8.ToArray(), "report.png"),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_files.file_type", PostFileAsync(w.Huda, record, "AssessmentReport", content, name));
        }

        Assert.Equal(3, Files(Assert.Single(Records(await PageAsync(w.Huda, w.Student)))).Length);
    }

    [Fact]
    public async Task AnExcelFile_IsAcceptedOnlyAsAnAssessmentReport_AndOnlyWhenItIsAWorkbook()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        byte[] workbook = Package("xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");

        foreach (string kind in new[] { "Report", "ScoreSheet", "Audiogram", "EyeReport", "GeneticTest", "Translation", "Other" })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_files.excel_only_for_assessment_report",
                PostFileAsync(w.Huda, record, kind, workbook, "centre.xlsx"));
        }

        // A Word document, a workbook with macros, any other zip file, and a zip file cut short.
        foreach (byte[] other in new[]
        {
            Package("word/document.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"),
            Package("xl/workbook.xml", "application/vnd.ms-excel.sheet.macroEnabled.main+xml"),
            Zip(("xl/workbook.xml", "<workbook/>")),
            workbook[..(workbook.Length / 2)],
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_files.file_type",
                PostFileAsync(w.Huda, record, "AssessmentReport", other, "centre.xlsx"));
        }

        JsonElement file = Assert.Single(Files(await AttachAsync(w.Huda, record, "AssessmentReport", workbook, "centre.xlsx")));
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Text(file, "contentType"));
        Assert.Equal(workbook, await (await OpenAsync(w.Huda, Id(file))).Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task AFileOfExactlyTenMegabytesIsAccepted_AndALargerOneIsRefused()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_files.file_too_large",
            PostFileAsync(w.Huda, record, "Report", TestFile.Pdf(10_485_761).Content));

        JsonElement file = Assert.Single(Files(await AttachAsync(w.Huda, record, "Report", TestFile.Pdf(10_485_760).Content)));
        Assert.Equal(10_485_760, file.GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public async Task ASupervisorOpensTheFilesOfTheirBranch_AndTheHeadSupervisorThoseOfAnyStudent()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid inJeddah = await RegisterAsync(w.Ahmed, Jeddah, "1800000002");
        JsonElement salems = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        JsonElement jeddahs = await AddAsync(w.Omar, inJeddah, new { diagnosisId = w.Catalog.Autism });

        Guid byHuda = Id(Files(await AttachAsync(w.Huda, salems, "Report", Pdf, "تقرير.pdf"))[0]);
        Guid byLayla = Id(Files(await AttachAsync(w.Layla, jeddahs, "Report", Pdf))[0]);

        HttpResponseMessage opened = await OpenAsync(w.Huda, byHuda);
        Assert.Equal(Pdf, await opened.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", opened.Content.Headers.ContentType!.MediaType);
        Assert.Equal("تقرير.pdf", opened.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.True(opened.Headers.CacheControl is { Private: true, NoCache: true });
        Assert.Equal("nosniff", Assert.Single(opened.Headers.GetValues("X-Content-Type-Options")));
        await OpenAsync(w.Layla, byHuda);
        await OpenAsync(w.Layla, byLayla);
        await OpenAsync(w.Omar, byLayla);
        foreach ((HttpClient reader, Guid student) in new[] { (w.Huda, w.Student), (w.Layla, w.Student), (w.Layla, inJeddah) })
        {
            JsonElement page = await PageAsync(reader, student);
            Assert.True(page.GetProperty("canAdd").GetBoolean());
            Assert.True(page.GetProperty("canOpenFiles").GetBoolean());
        }
    }

    [Fact]
    public async Task ForASupervisorOfAnotherBranch_ATeacherAndEveryoneElse_TheFileDoesNotExist()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid file = Id(Files(await AttachAsync(w.Huda, record, "Report", Pdf))[0]);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", "teacher", Riyadh);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        using HttpClient admin = await AdminAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient manal = await StaffAsync(w.Ahmed, "manal", BranchManager, Jeddah);

        foreach (HttpClient outsider in new[] { w.Omar, teacher, mohamed, admin, guardian, manal })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.students.not_found", outsider.GetAsync(TestApi.Url(RecordsOf(w.Student))));
            await AssertFileHiddenAsync(outsider, file);
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_diagnoses.not_found", PostFileAsync(outsider, record, "Report", Pdf));
        }

        await AssertFileHiddenAsync(w.Huda, Guid.CreateVersion7());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync(TestApi.Url(FileUrl(file)))).StatusCode);
        Assert.Empty(await OpeningsAsync(w.Huda, file));
        Assert.Single(Files(Assert.Single(Records(await PageAsync(w.Huda, w.Student)))));
    }

    [Fact]
    public async Task ABranchManagerAndTheOrganizationAdministratorOpen_WithEachOpeningLogged_AndTheAcademicCoordinatorIsRefused()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid file = Id(Files(await AttachAsync(w.Huda, record, "Report", Pdf))[0]);
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);

        foreach (HttpClient reader in new[] { sara, w.Ahmed })
        {
            JsonElement page = await PageAsync(reader, w.Student);
            Assert.True(page.GetProperty("canOpenFiles").GetBoolean());
            Assert.False(page.GetProperty("canAdd").GetBoolean());
            Assert.Equal(file, Id(Assert.Single(Files(Assert.Single(Records(page))))));
            await OpenAsync(reader, file);
        }

        // The records without the files.
        JsonElement hers = await PageAsync(nora, w.Student);
        Assert.False(hers.GetProperty("canOpenFiles").GetBoolean());
        Assert.False(hers.GetProperty("canAdd").GetBoolean());
        Assert.Equal(JsonValueKind.Null, Assert.Single(Records(hers)).GetProperty("files").ValueKind);
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_files.not_found", nora.GetAsync(TestApi.Url(FileUrl(file))));

        // Of these only a Supervisor attaches and reads the log.
        foreach (HttpClient reader in new[] { sara, w.Ahmed, nora })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.medical_diagnoses.supervisor_only", PostFileAsync(reader, record, "Report", Pdf));
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_files.not_found", reader.GetAsync(TestApi.Url($"{FileUrl(file)}/openings")));
        }

        Assert.Equal([ApiFactory.Ahmed, ApiFactory.Sara], await OpenedByAsync(w.Huda, file));
    }

    [Fact]
    public async Task ASpecialistOnTheCareTeam_AttachesAndOpensFiles_WithEachOpeningLogged_UntilTheyLeaveIt()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid hudas = Id(Files(await AttachAsync(w.Huda, record, "Other", Pdf))[0]);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        await AssertFileHiddenAsync(mohamed, hudas);
        Guid member = await JoinCareTeamAsync(w, ApiFactory.Mohamed);

        JsonElement page = await PageAsync(mohamed, w.Student);
        Assert.Equal((true, true, false), May(page));
        Assert.Equal(hudas, Id(Assert.Single(Files(Assert.Single(Records(page))))));
        Assert.True(await IsReportMissingAsync(mohamed, w.Student));

        JsonElement[] files = Files(await AttachAsync(mohamed, record, "Report", Pdf));
        Assert.Equal(["huda", "Mohamed Al-Otaibi"], files.Select(f => Text(f.GetProperty("attachedBy"), "fullName")));
        Assert.False(await IsReportMissingAsync(mohamed, w.Student));
        Guid his = Id(files[1]);
        foreach (Guid file in new[] { hudas, his, his })
        {
            Assert.Equal(Pdf, await (await OpenAsync(mohamed, file)).Content.ReadAsByteArrayAsync());
        }

        Assert.Equal([ApiFactory.Mohamed], await OpenedByAsync(w.Huda, hudas));
        Assert.Equal([ApiFactory.Mohamed, ApiFactory.Mohamed], await OpenedByAsync(w.Huda, his));

        // A record of his own shows its files to him as well, none so far.
        JsonElement added = await AddAsync(mohamed, w.Student, new { diagnosisId = w.Catalog.Adhd });
        Assert.Empty(Files(added));

        // What is expected of a report, and the log, stay with the Supervisors.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.medical_diagnoses.supervisor_only", ExpectAsync(mohamed, added, null, true));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_files.not_found", mohamed.GetAsync(TestApi.Url($"{FileUrl(his)}/openings")));

        await LeaveCareTeamAsync(w, member);
        await AssertNothingLeftAsync(mohamed, w.Student, record, his);
        Assert.Equal(2, (await OpeningsAsync(w.Huda, his)).Length);
    }

    [Fact]
    public async Task ATeacherOnTheCareTeam_SeesTheMedicalDiagnosesWithoutTheirFiles_UntilTheyLeaveIt()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid file = Id(Files(await AttachAsync(w.Huda, record, "Other", Pdf))[0]);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", "teacher", Riyadh);
        Guid member = await JoinCareTeamAsync(w, "teacher@masara.test");

        JsonElement page = await PageAsync(teacher, w.Student);
        Assert.Equal((false, false, false), May(page));
        JsonElement shown = Assert.Single(Records(page));
        Assert.Equal((Id(record), "Missing", JsonValueKind.Null), (Id(shown), Text(shown, "report"), shown.GetProperty("files").ValueKind));
        Assert.True(await IsReportMissingAsync(teacher, w.Student));

        await AssertFileHiddenAsync(teacher, file);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.medical_diagnoses.supervisor_only", PostFileAsync(teacher, record, "Report", Pdf));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.medical_diagnoses.supervisor_only", ExpectAsync(teacher, record, null, true));
        Assert.Empty(await OpeningsAsync(w.Huda, file));

        await LeaveCareTeamAsync(w, member);
        await AssertNothingLeftAsync(teacher, w.Student, record, file);
    }

    [Fact]
    public async Task ATeacherOnTheCareTeam_WhoIsAlsoTheBranchManager_OpensTheFilesAsThat()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid file = Id(Files(await AttachAsync(w.Huda, record, "Report", Pdf))[0]);
        using HttpClient both = await StaffAsync(w.Ahmed, "both", "teacher", Riyadh);
        await JoinCareTeamAsync(w, "both@masara.test");
        await AssertFileHiddenAsync(both, file);

        Guid user = await Factory.UserIdAsync("both@masara.test");
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, user, await Factory.RoleIdAsync(BranchManager), Riyadh)).StatusCode);

        Assert.Equal((false, true, false), May(await PageAsync(both, w.Student)));
        await OpenAsync(both, file);
        Assert.Equal(["both@masara.test"], await OpenedByAsync(w.Huda, file));
    }

    [Fact]
    public async Task EveryOpening_IsLoggedWithWhoAndWhen_TheNewestFirst_AndEachFileHasItsOwnLog()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        await AttachAsync(w.Huda, record, "Report", Pdf);
        Guid[] files = [.. Files(await AttachAsync(w.Huda, record, "Other", Pdf)).Select(Id)];

        // Neither attaching nor listing is an opening.
        Assert.Empty(await OpeningsAsync(w.Huda, files[0]));

        await OpenAsync(w.Huda, files[0]);
        await OpenAsync(w.Layla, files[0]);
        await OpenAsync(w.Huda, files[0]);

        JsonElement[] openings = await OpeningsAsync(w.Layla, files[0]);
        Assert.Equal(["huda", "layla", "huda"], openings.Select(o => Text(o.GetProperty("openedBy"), "fullName")));
        DateTimeOffset[] at = [.. openings.Select(o => o.GetProperty("openedAt").GetDateTimeOffset())];
        Assert.Equal(at.OrderDescending(), at);
        Assert.All(at, moment => Assert.InRange(moment, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.Empty(await OpeningsAsync(w.Huda, files[1]));
    }

    [Fact]
    public async Task WhenTheLogCannotBeWritten_TheFileIsNotServed()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid file = Id(Files(await AttachAsync(w.Huda, record, "Report", Pdf))[0]);

        await WhileNoRowCanBeAddedAsync("medical_file_openings", async () =>
        {
            HttpResponseMessage failed = await w.Huda.GetAsync(TestApi.Url(FileUrl(file)));
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.DoesNotContain("%PDF", await failed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        });

        await OpenAsync(w.Huda, file);
        Assert.Single(await OpeningsAsync(w.Huda, file));
    }

    [Fact]
    public async Task AFileThatIsNotInTheStorage_IsNotLoggedAsOpened()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid file = Id(Files(await AttachAsync(w.Huda, record, "Report", Pdf))[0]);
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IFileStorage>().DeleteAsync(
                await Factory.ScalarAsync<string>("select \"StorageKey\" from diagnosis.medical_files where \"Id\" = @file", ("file", file)));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_files.not_found", w.Huda.GetAsync(TestApi.Url(FileUrl(file))));

        Assert.Empty(await OpeningsAsync(w.Huda, file));
    }

    [Fact]
    public async Task AFileWhoseRecordCannotBeSaved_IsNotLeftInTheStorage()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });

        // A host on the same database with a storage of its own, so that its files can be counted.
        DirectoryInfo root = Directory.CreateTempSubdirectory("masara-medical-files-");
        try
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("Files:Local:Root", root.FullName));
            using HttpClient huda = host.CreateClient();
            huda.DefaultRequestHeaders.Authorization = w.Huda.DefaultRequestHeaders.Authorization;
            await AttachAsync(huda, record, "Report", Pdf);

            await WhileNoRowCanBeAddedAsync("medical_files", async () =>
                Assert.Equal(HttpStatusCode.InternalServerError, (await PostFileAsync(huda, record, "Other", Pdf)).StatusCode));

            Assert.Single(root.GetFiles("*", SearchOption.AllDirectories));
            Assert.Single(Files(Assert.Single(Records(await PageAsync(huda, w.Student)))));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AFile_IsNeverDeleted_AndAttachingItIsAuditedWithWhoAndWhen_WithoutWhatItIs()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid file = Id(Files(await AttachAsync(w.Huda, record, "Audiogram", Pdf, "SECRET-NAME.pdf"))[0]);
        string key = await Factory.ScalarAsync<string>("select \"StorageKey\" from diagnosis.medical_files where \"Id\" = @file", ("file", file));

        foreach (string url in new[] { FileUrl(file), $"{FilesOf(record)}/{file}", FilesOf(record) })
        {
            Assert.Contains((await w.Huda.DeleteAsync(TestApi.Url(url))).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        }

        await OpenAsync(w.Huda, file);
        JsonElement entry = Assert.Single(await AuditAsync(w.Ahmed, "MedicalFile", file));
        Assert.Equal(("Create", "huda@masara.test"), (Text(entry, "action"), Text(entry, "userEmail")));
        Assert.InRange(entry.GetProperty("timestamp").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.Equal(Id(record).ToString(), Text(entry.GetProperty("newValues"), "MedicalDiagnosisId"));
        Assert.All(new[] { "SECRET-NAME", "Audiogram", key }, told => Assert.DoesNotContain(told, entry.GetRawText(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARecordShowsReportMissing_UntilAFileOfKindReportIsAttached_AndItsStateDoesNotChange()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement added = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });

        // With no file at all it is a full record.
        Assert.Equal(("Missing", "Current"), (Text(added, "report"), Text(added, "state")));
        Assert.Empty(Files(added));
        Assert.Equal("Missing", Text(Assert.Single(Records(await PageAsync(w.Huda, w.Student))), "report"));

        foreach (string kind in new[] { "AssessmentReport", "ScoreSheet", "Audiogram", "EyeReport", "GeneticTest", "Translation", "Other" })
        {
            Assert.Equal("Missing", Text(await AttachAsync(w.Huda, added, kind, Pdf), "report"));
        }

        JsonElement answer = await AttachAsync(w.Huda, added, "Report", Pdf);
        Assert.Equal(("OnFile", "Current"), (Text(answer, "report"), Text(answer, "state")));

        // A record that no longer applies keeps its state too, and its report can still come.
        JsonElement old = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Adhd });
        Assert.Equal(HttpStatusCode.OK, (await MarkAsync(w.Huda, old)).StatusCode);
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        Assert.Equal([("Missing", "NoLongerApplies"), ("OnFile", "Current")],
            Records(await PageAsync(nora, w.Student)).Select(r => (Text(r, "report"), Text(r, "state"))));
        JsonElement late = await AttachAsync(w.Huda, old, "Report", Pdf);
        Assert.Equal(("OnFile", "NoLongerApplies"), (Text(late, "report"), Text(late, "state")));
    }

    [Fact]
    public async Task TheProfileShowsMedicalReportMissing_WithNoMedicalDiagnosis_OrWithACurrentOneWithoutItsReport()
    {
        using DiagnosisWorld w = await WorldAsync();
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));

        JsonElement autism = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));
        await AttachAsync(w.Huda, autism, "Other", Pdf);
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));
        await AttachAsync(w.Huda, autism, "Report", Pdf);
        Assert.False(await IsReportMissingAsync(w.Huda, w.Student));

        // One of two is enough. A record that no longer applies does not count.
        JsonElement adhd = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Adhd });
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));
        await MarkAsync(w.Huda, adhd);
        Assert.False(await IsReportMissingAsync(w.Huda, w.Student));
        await MarkAsync(w.Huda, autism);
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));

        // "Not required" stops the profile from asking, and can be taken back.
        JsonElement hearing = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.HearingLoss });
        JsonElement notRequired = await ExpectedAsync(w.Huda, hearing, null, true);
        Assert.Equal("NotRequired", Text(notRequired, "report"));
        Assert.False(await IsReportMissingAsync(w.Huda, w.Student));
        Assert.Equal("Missing", Text(await ExpectedAsync(w.Huda, notRequired, null, false), "report"));
        Assert.True(await IsReportMissingAsync(w.Huda, w.Student));
    }

    [Fact]
    public async Task OnlyTheReadersOfTheDiagnosis_AreToldThatTheReportIsMissing()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", "teacher", Riyadh);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        using HttpClient admin = await AdminAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        foreach (HttpClient reader in new[] { w.Huda, w.Layla, sara, nora, w.Ahmed })
        {
            Assert.True(await IsReportMissingAsync(reader, w.Student));
        }

        foreach (HttpClient outsider in new[] { w.Omar, teacher, mohamed, admin, guardian })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.students.not_found", outsider.GetAsync(TestApi.Url(MarkOf(w.Student))));
        }
    }

    [Fact]
    public async Task TheMissingReport_BlocksNothing()
    {
        using DiagnosisWorld w = await WorldAsync();
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });

        // Referred, assessed, enrolled and moved to another branch.
        JsonElement referral = await SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/referrals",
            new { studentId = w.Student, report = "لا يتابع الدرس" }, HttpStatusCode.Created);
        JsonElement accepted = await SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/referrals/{Id(referral)}/accept", null, HttpStatusCode.OK);
        Assert.Equal("InProgress", Text(await SendAsync(w.Huda, HttpMethod.Get,
            $"{Diagnosis}/educational-diagnoses/{accepted.GetProperty("educationalDiagnosisId").GetGuid()}", null, HttpStatusCode.OK), "state"));
        await MoveToJeddahAsync(w.Ahmed, w.Student);

        Assert.True(await IsReportMissingAsync(w.Omar, w.Student));
    }

    [Fact]
    public async Task ASupervisorSetsWhatIsExpectedOfTheReport_ADateFromTodayOn_OrNotRequired_NotBoth()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Assert.Equal(JsonValueKind.Null, record.GetProperty("reportExpectedOn").ValueKind);

        HttpResponseMessage saved = await ExpectAsync(w.Huda, record, InDays(0), false);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonElement today = await saved.ReadAsync<JsonElement>();
        Assert.Equal((InDays(0), "Missing"), (Text(today, "reportExpectedOn"), Text(today, "report")));
        Assert.Equal($"\"{Version(today)}\"", saved.Headers.ETag!.Tag);
        JsonElement later = await ExpectedAsync(w.Layla, today, InDays(7), false);
        Assert.Equal(InDays(7), Text(Assert.Single(Records(await PageAsync(w.Huda, w.Student))), "reportExpectedOn"));

        await AssertInvalidAsync("expectedOn", ExpectAsync(w.Huda, later, InDays(-1), false));
        await AssertInvalidAsync("expectedOn", ExpectAsync(w.Huda, later, InDays(7), true));
        await AssertInvalidAsync("notRequired", ExpectAsync(w.Huda, later, InDays(7), null));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "common.concurrency_conflict", ExpectAsync(w.Huda, record, null, true));
        Assert.Equal(InDays(7), Text(Assert.Single(Records(await PageAsync(w.Huda, w.Student))), "reportExpectedOn"));

        // Not required takes the date away.
        JsonElement notRequired = await ExpectedAsync(w.Huda, later, null, true);
        Assert.Equal(("NotRequired", null), (Text(notRequired, "report"), Text(notRequired, "reportExpectedOn")));

        // Nothing is expected any more once the report is there.
        JsonElement dated = await ExpectedAsync(w.Huda, notRequired, InDays(7), false);
        JsonElement arrived = await AttachAsync(w.Huda, dated, "Report", Pdf);
        Assert.Equal(("OnFile", null), (Text(arrived, "report"), Text(arrived, "reportExpectedOn")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "diagnosis.medical_diagnoses.report_on_file", ExpectAsync(w.Huda, arrived, InDays(8), false));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "diagnosis.medical_diagnoses.report_on_file", ExpectAsync(w.Huda, arrived, null, true));

        JsonElement[] changes = [.. (await AuditAsync(w.Ahmed, "MedicalDiagnosis", Id(record))).Where(e => Text(e, "action") == "Update")];
        Assert.Equal(4, changes.Length);
        JsonElement byLayla = Assert.Single(changes, e => Text(e, "userEmail") == "layla@masara.test");
        Assert.Equal(InDays(7), Text(byLayla.GetProperty("newValues"), "ReportExpectedOn"));
    }

    [Fact]
    public async Task OnlyASupervisorOfTheStudent_SetsWhatIsExpected()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", "teacher", Riyadh);
        using HttpClient admin = await AdminAsync();

        foreach (HttpClient reader in new[] { sara, nora, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.medical_diagnoses.supervisor_only", ExpectAsync(reader, record, null, true));
        }

        foreach (HttpClient outsider in new[] { w.Omar, teacher, admin })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_diagnoses.not_found", ExpectAsync(outsider, record, null, true));
        }

        Assert.Equal("Missing", Text(Assert.Single(Records(await PageAsync(w.Huda, w.Student))), "report"));
    }

    [Fact]
    public async Task OnTheExpectedDate_TheSupervisorsOfTheBranchAreRemindedOnce_InTheAppOnly()
    {
        MoveTo(1, 10);
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        await AttachAsync(w.Huda, record, "Other", Pdf, "SECRET-NAME.pdf");
        await ExpectedAsync(w.Huda, record, InDays(2), false);

        // 23:00 of the day before in Riyadh.
        MoveTo(1, 23);
        await RunRemindersAsync();
        Assert.Empty(await RemindersAsync("huda", Riyadh));

        // 01:00 of the day itself, when it is still the day before in UTC.
        Factory.Console.Clear();
        MoveTo(1, 1);
        await RunRemindersAsync();
        Assert.Single(await RemindersAsync("huda", Riyadh));

        // Not when the job runs again, nor on another day.
        await RunRemindersAsync();
        MoveTo(3, 12);
        await RunRemindersAsync();

        string[] secrets = ["SECRET-NAME", "توحد", "Autism", "ASD"];

        // The one who set the date is told too: nobody acted.
        foreach (string name in new[] { "huda", "reem" })
        {
            JsonElement reminder = Assert.Single(await RemindersAsync(name, Riyadh));
            Assert.Equal($"/diagnosis/students/{w.Student}", Text(reminder, "link"));
            Assert.Contains("سالم", Text(reminder, "bodyAr"), StringComparison.Ordinal);
            Assert.All(secrets, told => Assert.DoesNotContain(told, reminder.GetRawText(), StringComparison.Ordinal));
        }

        Assert.Empty(await RemindersAsync("omar", Jeddah));
        Assert.Empty(await RemindersAsync("layla", null));
        using HttpClient ahmed = await AhmedAsync();
        Assert.Empty(await ToldAsync(ahmed));
        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains("[notifications:console]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AChangedDate_RemindsAgain_AndTheSupervisorsAreThoseOfTheBranchTheStudentIsInNow()
    {
        MoveTo(1, 10);
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        JsonElement first = await ExpectedAsync(w.Huda, record, InDays(0), false);
        await RunRemindersAsync();
        Assert.Single(await RemindersAsync("huda", Riyadh));

        // Away and back to a date that was told already: once per date.
        JsonElement away = await ExpectedAsync(w.Huda, first, InDays(3), false);
        JsonElement back = await ExpectedAsync(w.Huda, away, InDays(0), false);
        await RunRemindersAsync();
        Assert.Single(await RemindersAsync("huda", Riyadh));

        await ExpectedAsync(w.Huda, back, InDays(3), false);
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        MoveTo(3, 9);
        await RunRemindersAsync();
        Assert.Single(await RemindersAsync("huda", Riyadh));
        Assert.Single(await RemindersAsync("omar", Jeddah));
    }

    [Fact]
    public async Task NobodyIsReminded_OfAReportThatArrived_OrIsNotRequired_OrOfARecordThatNoLongerApplies()
    {
        MoveTo(1, 10);
        using DiagnosisWorld w = await WorldAsync();
        var records = new JsonElement[4];
        for (int i = 0; i < records.Length; i++)
        {
            records[i] = await ExpectedAsync(w.Huda, await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism }), InDays(1), false);
        }

        await AttachAsync(w.Huda, records[0], "Report", Pdf);
        await ExpectedAsync(w.Huda, records[1], null, true);
        await MarkAsync(w.Huda, records[2]);
        await ExpectedAsync(w.Huda, records[3], null, false);

        MoveTo(2, 10);
        await RunRemindersAsync();
        Assert.Empty(await RemindersAsync("huda", Riyadh));
    }

    [Fact]
    public async Task TheDate_IsReachedOnTheClockOfTheBranch()
    {
        MoveTo(1, 10);
        using DiagnosisWorld w = await WorldAsync();
        Assert.Equal(HttpStatusCode.OK, (await SetAsync(w.Ahmed, $"localization.timeZone/branches/{Riyadh}", "Asia/Tokyo")).StatusCode);
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        await ExpectedAsync(w.Huda, record, InDays(1), false);

        // 23:00 in Tokyo, six hours ahead, and then 01:00.
        MoveTo(0, 17);
        await RunRemindersAsync();
        Assert.Empty(await RemindersAsync("huda", Riyadh));
        MoveTo(0, 19);
        await RunRemindersAsync();
        Assert.Single(await RemindersAsync("huda", Riyadh));
    }

    private static (bool Add, bool OpenFiles, bool Edit) May(JsonElement page) =>
        (page.GetProperty("canAdd").GetBoolean(), page.GetProperty("canOpenFiles").GetBoolean(), page.GetProperty("canEdit").GetBoolean());

    /// <summary>Huda puts them on Salem's care team.</summary>
    private async Task<Guid> JoinCareTeamAsync(DiagnosisWorld w, string email)
    {
        Guid userId = await Factory.UserIdAsync(email);
        await SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/students/{w.Student}/care-team", new { userId }, HttpStatusCode.Created);
        return userId;
    }

    private static Task LeaveCareTeamAsync(DiagnosisWorld w, Guid member) =>
        SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/students/{w.Student}/care-team/{member}/remove", null, HttpStatusCode.OK);

    /// <summary>The page, the mark, the file, its log and attaching: for them none of it exists any more.</summary>
    private static async Task AssertNothingLeftAsync(HttpClient client, Guid student, JsonElement record, Guid file)
    {
        foreach (string url in new[] { RecordsOf(student), MarkOf(student) })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.students.not_found", client.GetAsync(TestApi.Url(url)));
        }

        await AssertFileHiddenAsync(client, file);
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_diagnoses.not_found", PostFileAsync(client, record, "Report", Pdf));
    }

    private static string MarkOf(Guid student) => $"{Diagnosis}/students/{student}/report-mark";

    private static async Task<bool> IsReportMissingAsync(HttpClient client, Guid student) =>
        (await SendAsync(client, HttpMethod.Get, MarkOf(student), null, HttpStatusCode.OK)).GetProperty("medicalReportMissing").GetBoolean();

    private static Task<HttpResponseMessage> ExpectAsync(HttpClient client, JsonElement record, string? expectedOn, bool? notRequired) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{Diagnosis}/medical-diagnoses/{Id(record)}/report-expectation", new { expectedOn, notRequired }, Version(record));

    private static async Task<JsonElement> ExpectedAsync(HttpClient client, JsonElement record, string? expectedOn, bool? notRequired)
    {
        HttpResponseMessage response = await ExpectAsync(client, record, expectedOn, notRequired);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsync<JsonElement>();
    }

    private DateTimeOffset InRiyadh => Factory.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(3));

    /// <summary>The date in Riyadh so many days from the day the clock is on.</summary>
    private string InDays(int days) => InRiyadh.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Moves the clock on to this hour in Riyadh, so many days from now. Whoever signed in before has to sign in
    /// again after more than a few minutes.</summary>
    private void MoveTo(int days, int hour)
    {
        DateTimeOffset now = InRiyadh;
        Factory.Clock.Advance(new DateTimeOffset(now.Date.AddDays(days).AddHours(hour), now.Offset) - now);
    }

    private async Task RunRemindersAsync()
    {
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == "diagnosis.report-reminders").RunAsync(CancellationToken.None);
        }

        for (int i = 0; await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where processed_utc is null") > 0; i++)
        {
            Assert.True(i < 20, "The outbox was not delivered.");
            await Factory.ProcessOutboxAsync();
        }
    }

    private async Task<JsonElement[]> RemindersAsync(string name, Guid? branch)
    {
        using HttpClient client = await Factory.SignInAsync($"{name}@masara.test", NewPassword, branch);
        return await ToldAsync(client);
    }

    private static async Task<JsonElement[]> ToldAsync(HttpClient client) =>
        [.. (await SendAsync(client, HttpMethod.Get, "/api/v1/notifications/me", null, HttpStatusCode.OK)).GetProperty("page").GetProperty("items")
            .EnumerateArray().Where(n => Text(n, "templateKey") == "diagnosis.report_expected")];

    private static string FileUrl(Guid file) => $"{Diagnosis}/medical-files/{file}";

    private static async Task<HttpResponseMessage> OpenAsync(HttpClient client, Guid file)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(FileUrl(file)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response;
    }

    private static async Task<JsonElement[]> OpeningsAsync(HttpClient client, Guid file) =>
        [.. (await SendAsync(client, HttpMethod.Get, $"{FileUrl(file)}/openings", null, HttpStatusCode.OK)).EnumerateArray()];

    /// <summary>The emails of those who opened it, in order of the alphabet.</summary>
    private async Task<string[]> OpenedByAsync(HttpClient client, Guid file)
    {
        List<string> emails = [];
        foreach (JsonElement opening in await OpeningsAsync(client, file))
        {
            emails.Add(await Factory.ScalarAsync<string>("select \"Email\" from identity.users where \"Id\" = @id", ("id", Id(opening.GetProperty("openedBy")))));
        }

        return [.. emails.Order(StringComparer.Ordinal)];
    }

    private static async Task<JsonElement[]> AuditAsync(HttpClient client, string entity, Guid id) =>
        [.. (await SendAsync(client, HttpMethod.Get, $"/api/v1/audit?entity={entity}&entityId={id}", null, HttpStatusCode.OK))
            .GetProperty("items").EnumerateArray()];

    /// <summary>Neither the file nor its log exists for them.</summary>
    private static async Task AssertFileHiddenAsync(HttpClient client, Guid file)
    {
        foreach (string url in new[] { FileUrl(file), $"{FileUrl(file)}/openings" })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_files.not_found", client.GetAsync(TestApi.Url(url)));
        }
    }

    private static async Task AssertInvalidAsync(string field, Task<HttpResponseMessage> request)
    {
        HttpResponseMessage refused = await request;
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        JsonElement errors = (await refused.ReadAsync<JsonElement>()).GetProperty("errors");
        Assert.All(errors.EnumerateArray(), e => Assert.Equal(field, Text(e, "field")));
        Assert.NotEqual(0, errors.GetArrayLength());
    }

    /// <summary>Makes the database refuse every new row of the table meanwhile.</summary>
    private async Task WhileNoRowCanBeAddedAsync(string table, Func<Task> act)
    {
        await Factory.ExecuteAsync($"alter table diagnosis.{table} add constraint no_new_rows check (false) not valid");
        try
        {
            await act();
        }
        finally
        {
            await Factory.ExecuteAsync($"alter table diagnosis.{table} drop constraint no_new_rows");
        }
    }

    /// <summary>An Office file with nothing in it: the part that is its main one, and the type it states for it.</summary>
    private static byte[] Package(string mainPart, string type) => Zip(
        ("[Content_Types].xml", $"""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="xml" ContentType="application/xml"/><Override PartName="/{mainPart}" ContentType="{type}"/></Types>
            """),
        ("_rels/.rels", $"""
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="{mainPart}"/></Relationships>
            """),
        (mainPart, "<main/>"));

    private static byte[] Zip(params (string Name, string Text)[] parts)
    {
        using MemoryStream file = new();
        using (ZipArchive zip = new(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in parts)
            {
                using Stream part = zip.CreateEntry(name).Open();
                part.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return file.ToArray();
    }

    private static string FilesOf(JsonElement record) => $"{Diagnosis}/medical-diagnoses/{Id(record)}/files";

    /// <summary>Posts the form. A null leaves that field out.</summary>
    private static async Task<HttpResponseMessage> PostFileAsync(HttpClient client, JsonElement record, string? kind, byte[]? content, string fileName = "file.pdf")
    {
        using MultipartFormDataContent form = [];
        form.Add(new StringContent("a form is never empty"), "note");
        if (kind is not null)
        {
            form.Add(new StringContent(kind), "kind");
        }

        if (content is not null)
        {
            form.Add(new ByteArrayContent(content), "file", fileName);
        }

        return await client.PostAsync(TestApi.Url(FilesOf(record)), form);
    }

    private static async Task<JsonElement> AttachAsync(HttpClient client, JsonElement record, string kind, byte[] content, string fileName = "file.pdf")
    {
        HttpResponseMessage response = await PostFileAsync(client, record, kind, content, fileName);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsync<JsonElement>();
    }

    private static JsonElement[] Files(JsonElement record) => [.. record.GetProperty("files").EnumerateArray()];
}
