using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Erasure;
using Integration.Tests.Conversations;
using Integration.Tests.Diagnosis;
using Integration.Tests.Iep;
using Integration.Tests.Students;
using Npgsql;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>A student with data in every module: after the erasure nothing in the database or among the files says who it was.</summary>
public sealed class WholeFileErasureTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    /// <summary>Where a progress report, its discussion and the request that it answers stand.</summary>
    private static readonly string[] ReportTables =
        ["iep.progress_reports", "iep.report_comments", "iep.report_notes", "iep.report_openings", "conversations.report_discussions",
            "conversations.report_request_links"];

    private const string Centre = "مركز النطق التجريبي";
    private const string OtherCentre = "مركز التأهيل التجريبي";
    private const string Medication = "METHYL-TEST 5 mg";

    /// <summary>What only the data of Salem and his father holds.</summary>
    private static readonly string[] Traces =
    [
        "سالم خالد", "1800000001", "2800000001", "580000001", "g1800000001@parents.test", "Looks up", "يصرخ في الصف", "SECRET-", Centre, OtherCentre, Medication, "كيف نساعده",
    ];

    [Fact]
    public async Task NothingSaysWhoItWas_AndNoFileIsLeft()
    {
        string[] filesBefore = Stored();
        using Recording r = await RecordingAsync();
        await FillAsync(r);
        Guid[] ids = await IdsOfAsync(r.World.Student);
        Guid father = await Factory.ScalarAsync<Guid>("select \"UserId\" from students.student_guardians where \"StudentId\" = @id", ("id", r.World.Student));
        Assert.True(Stored().Except(filesBefore).Count() >= 8);
        // The search finds what it looks for.
        Assert.All(Traces, trace => Assert.NotEmpty(FindAsync(trace).GetAwaiter().GetResult()));
        Assert.Equal(ReportTables.Select(t => $"{t} 1"), await CountedAsync());

        await Factory.SetNameEnAsync("huda@masara.test", "Huda in English");
        StudentErased erased = await Factory.Services.EraseAsync(r.World.Student, ErasureParts.All);

        Assert.Equal(ReportTables.Select(t => $"{t} 0"), await CountedAsync());

        List<string> left = [];
        foreach (string trace in Traces.Concat(ids.Select(i => i.ToString())))
        {
            left.AddRange((await FindAsync(trace)).Select(table => $"{trace} in {table}"));
        }

        // The log still says that somebody did something, by the id of an account that is gone, and that this account was erased.
        Assert.Equal(
            [.. new[]
            {
                $"{r.World.Student} in students.erasures",
                $"{father} in identity.erased_accounts",
                $"{father} in identity.security_events",
                $"{father} in shared.audit_logs",
            }.Order(StringComparer.Ordinal)],
            left.Order(StringComparer.Ordinal));

        Assert.Equal([], Stored().Except(filesBefore));
        Assert.Equal(
            ["Guardian", $"OutsideCentre {OtherCentre}", $"OutsideCentre {Centre}", "PrintedIep huda Huda in English"],
            erased.Recipients.Select(p => p.Kind == RecipientKind.Guardian ? "Guardian" : $"{p.Kind} {p.Name} {p.NameEn}".TrimEnd()));

        async Task<string[]> CountedAsync()
        {
            List<string> counted = [];
            foreach (string table in ReportTables)
            {
                counted.Add($"{table} {await Factory.ScalarAsync<long>($"select count(*) from {table}")}");
            }

            return [.. counted];
        }
    }

    [Fact]
    public async Task TheRest_LeavesTheMedicalRecords_AndTheMedicalPartTakesThem()
    {
        using Recording r = await RecordingAsync();
        await FillAsync(r);
        Guid student = r.World.Student;
        // One from the catalog, which offers it for a diagnosis: Salem's is too rare to be told.
        await Factory.ExecuteAsync("""
            update iep.iep_objectives set "CatalogObjectiveId" = gen_random_uuid(), "OwnText" = null, "AuthorId" = null, "SentAt" = null where "Id" = @id
            """, ("id", Id(Own(r.Iep, Looks))));
        string[] files = Stored();
        string records = await RecordsAsync();
        long entries = await Factory.ScalarAsync<long>("select count(*) from shared.audit_logs where module = 'diagnosis' and new_values is not null");
        Assert.True(entries > 0);

        await Factory.Services.EraseAsync(student, ErasureParts.Rest);

        Assert.Equal(records, await RecordsAsync());
        Assert.Equal(entries, await Factory.ScalarAsync<long>("select count(*) from shared.audit_logs where module = 'diagnosis' and new_values is not null"));
        Assert.Equal("iep.kept_medical_support", Assert.Single(await FindAsync(Medication)));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.ieps"));
        // The one Complete session, with its month and without its day. An Incomplete one and a change that nobody accepted are no result.
        Assert.Equal("Complete 5 2030-01-01", await Factory.ScalarAsync<string>("""
            select string_agg(concat('Complete ', r."Score", ' ', r."Month"), ', ') from iep.anonymous_session_results r
            join iep.anonymous_objectives o on o."Id" = r."AnonymousObjectiveId" join iep.anonymous_goals g on g."Id" = o."AnonymousGoalId"
            join iep.anonymous_ieps i on i."Id" = g."AnonymousIepId" join students.anonymous_students s on s."Id" = i."AnonymousStudentId"
            """));

        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.anonymous_objectives where \"CatalogObjectiveId\" is not null"));
        Assert.Equal(2030, await Factory.ScalarAsync<int>("select max(\"Year\") from iep.kept_medical_support"));

        // What came after it goes too: a photo, and an IEP of the diagnosis that is still there.
        string[] left = Stored();
        Assert.True(left.Length < files.Length);
        using (MultipartFormDataContent form = new() { { new ByteArrayContent(TestApi.Png), "file", "photo.png" } })
        {
            HttpResponseMessage photo = await r.World.Ahmed.PutAsync(TestApi.Url($"{Students}/{student}/photo"), form);
            Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        }

        await ApproveAgainAsync(r.World.Huda, await Factory.ScalarAsync<Guid>(
            "select \"Id\" from diagnosis.educational_diagnoses where \"PreviousDiagnosisId\" is not null"), r.World.World.Catalog.Developmental);
        await DrainOutboxAsync();
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.ieps"));

        await Factory.Services.EraseAsync(student, ErasureParts.Medical);

        Assert.Empty(Stored().Except(files));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.ieps"));

        Assert.Empty(await FindAsync(Medication));
        Assert.Equal("students.erasures", Assert.Single(await FindAsync(student.ToString())));
        Assert.Empty(await FindAsync("سالم خالد"));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from diagnosis.medical_diagnoses"));

        Task<string> RecordsAsync() => Factory.ScalarAsync<string>("""
            select concat((select json_agg(d order by d."Id") from diagnosis.educational_diagnoses d), (select json_agg(d order by d."Id") from diagnosis.medical_diagnoses d),
                (select json_agg(s order by s."Id") from diagnosis.sections s), (select json_agg(i order by i."Id") from diagnosis.section_items i),
                (select json_agg(f order by f."Id") from diagnosis.medical_files f), (select json_agg(m order by m."Id") from diagnosis.student_care_team_members m))
            """);
    }

    [Fact]
    public async Task AFollowUpCheck_StaysApartFromTheResults()
    {
        using Recording r = await RecordingAsync();
        await EnrolAsync(r.World);
        await CompleteAsync(r, 0);
        await ReadAsync(TryPutAsync(r.Huda, await OnlyIepAsync(r.Huda, r.World.Student), "settings", SettingsWith(r.Iep, s => s["followUpCheckDays"] = 1)));
        await MasterAsync(r, Looks);
        MoveToDate(Wednesday, 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient ahmed = await AhmedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], RecordOf(Wednesday, 45, null, null, Score(Own(r.Iep, Looks), 9))));
        await WithdrawAsync(ahmed, r.World.Student);
        await DrainOutboxAsync();

        await Factory.Services.EraseAsync(r.World.Student, ErasureParts.Rest);

        Assert.Equal("Mastered 5 false, Mastered 9 true", await Factory.ScalarAsync<string>("""
            select string_agg(concat(o."Status", ' ', r."Score", ' ', r."IsFollowUpCheck"::text), ', ' order by r."Score") from iep.anonymous_session_results r
            join iep.anonymous_objectives o on o."Id" = r."AnonymousObjectiveId"
            """));
    }

    // ---- the file

    private async Task FillAsync(Recording r)
    {
        SectionWorld w = r.World;
        JsonElement iep = r.Iep;
        await EnrolAsync(w);
        await ProposeAsync(r, 0);
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[2]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[2], RecordOf(Today, null, null, null, Score(Own(iep, Looks), 3)), finishLater: true));

        // An answer to its session form, a file that a Supervisor requires, and one that is there, was opened and is to go.
        Guid sessionForm = await SessionFileTestBase.FormAsync(w, "FILE-FORM", [], ("Slept well?", "BeforeSession", true));
        await ReadAsync(TryPostAsync(w.Huda, iep, "session-forms", new { sessionFormId = sessionForm }));
        JsonElement session = await ReadSessionAsync(r.Mohamed, r.Sessions[2]);
        await ReadAsync(TryRecordAsync(r.Mohamed, session, new
        {
            heldDate = Today, results = Array.Empty<object>(), answers = new[] { new { questionId = Id(session.GetProperty("questions")[0]), answer = "SECRET-ANSWER" } },
        }));
        await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Post, SessionUrl(session, "/required-files"), new { fileKind = "Video" }, null));
        session = await SessionFileTestBase.AddFileAsync(r.Mohamed, session, "Photo", TestFile.Of("SECRET-FILE.png", TestApi.Png));
        string file = SessionUrl(session, $"/files/{Id(session.GetProperty("files")[0])}");
        Assert.Equal(HttpStatusCode.OK, (await w.Huda.GetAsync(TestApi.Url(file))).StatusCode);
        await ReadAsync(SendVersionedAsync(r.Mohamed, HttpMethod.Post, $"{file}/remove", new { reason = "SECRET-REASON" }, null));
        foreach (string table in new[] { "answers", "required_files", "files", "file_openings", "file_removals" })
        {
            Assert.Equal(1, await Factory.ScalarAsync<long>($"select count(*) from iep.iep_session_{table}"));
        }

        // One that a Supervisor removed: it is hidden, and its content is still there.
        session = await SessionFileTestBase.AddFileAsync(r.Mohamed, session, "Audio");
        JsonElement hidden = session.GetProperty("files").EnumerateArray().Single(f => Text(f, "kind") == "Audio");
        await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Post, SessionUrl(session, $"/files/{Id(hidden)}/remove"), new { reason = "SECRET-HIDDEN" }, null));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.iep_session_files where \"RemovedAt\" is not null"));

        // The IEP.
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/staff-note", new { text = "SECRET-NOTE" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = Medication }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(await ServiceAsync(w, "SOCIAL"), w.MohamedId, outsideCentre: Centre)));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", new { accommodationId = await AccommodationAsync(w, "TIME"), forAllSubjects = true }));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(await ServiceAsync(w, "SWIM"), w.MohamedId)));
        await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", new
        {
            behaviour = "يصرخ في الصف", likelyReason = "Attention", strategyIds = new[] { await EntryAsync(w, "teaching-strategies", "PRAISE") }, responsibleId = w.MohamedId,
            replacementBehaviour = "يرفع يده", whatToDo = "نمدح",
        }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "NextStage", expectedDate = "2030-08-20" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "transition-plan/actions", new { description = "زيارة المدرسة", responsibleId = w.MohamedId, dueDate = "2030-03-01" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "family-role/practices", new { objectiveId = Id(Own(iep, Looks)), instruction = new { en = "Name things at dinner" } }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "team-meeting", new { heldOn = Today, attendees = "محمد" }));
        iep = await UploadAsync(w.Huda, $"{IepUrl(Id(iep))}/team-meeting/signed-copy");
        iep = await UploadAsync(w.Huda, $"{IepUrl(Id(iep))}/class-timetable");
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", new
        {
            reviewedOn = Today, recommendations = "SECRET-REVIEW",
            decisions = Services(iep, "academicServices").Concat(Services(iep)).Select(g => new { goalId = Id(g), decision = "Continue" }),
        }));
        await UploadAsync(w.Huda, $"{IepUrl(Id(iep))}/reviews/{Id(iep.GetProperty("reviews").GetProperty("items")[0])}/file");
        await GetAsync(w.Huda, $"{IepUrl(Id(iep))}/print");
        // Two after it: one that was deleted, and one that carries its objectives over.
        Assert.True((await TryDeleteDraftAsync(w.Huda, await PrepareNextAsync(w.Huda, iep), "SECRET-REASON")).IsSuccessStatusCode);
        await PrepareNextAsync(w.Huda, iep);
        await DrainOutboxAsync();

        // The diagnosis, begun again.
        using HttpClient father = await GuardianAsync(SalemsPhone);
        await UploadAsync(father, $"{Diagnosis}/my-children/{w.Student}/report-uploads", HttpStatusCode.Created);
        Guid record = Id(Records(await PageAsync(w.Huda, w.Student))[0]);
        using (MultipartFormDataContent form = new() { { new StringContent("Report"), "kind" }, { new ByteArrayContent(Pdf), "file", "سالم.pdf" } })
        {
            JsonElement attached = await ReadAsync(w.Huda.PostAsync(TestApi.Url($"{Diagnosis}/medical-diagnoses/{record}/files"), form), HttpStatusCode.Created);
            (await OpenAsync(w.Huda, Id(Files(attached)[0]))).Dispose();
        }

        await SendVersionedAsync(w.Huda, HttpMethod.Put, $"{Diagnosis}/medical-diagnoses/{record}/guardian-visibility", new { isHidden = true }, null);
        Guid again = Id(await SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/students/{w.Student}/re-diagnoses", new { useNewVersionOf = Array.Empty<Guid>() }, HttpStatusCode.Created));
        await ReadAsync(TryConsentAsync(w.Huda, again, Today));
        Guid consent = await Factory.ScalarAsync<Guid>("select \"Id\" from diagnosis.consents_on_file where \"EducationalDiagnosisId\" = @id", ("id", again));
        Assert.Equal(HttpStatusCode.OK, (await w.Huda.GetAsync(TestApi.Url($"{DiagnosisUrl(again)}/consents/{consent}/file"))).StatusCode);
        Guid section = Id(await PickAsync(w.Huda, again, w.Entries.Psychology));
        await ReadAsync(TryOutsideReportAsync(w.Huda, section, OtherCentre, Pdf));
        Assert.Equal(HttpStatusCode.OK, (await w.Huda.GetAsync(TestApi.Url($"{SectionUrl(section)}/outside-report/file"))).StatusCode);

        // The conversations, with the father and moved here from another student.
        const string conversations = "/api/v1/conversations";
        Guid question = Id(await SendAsync(
            father, HttpMethod.Post, $"{conversations}/questions", new { studentId = w.Student, title = "الواجبات", message = "كيف نساعده؟" }, HttpStatusCode.Created));
        await ConversationTestBase.WriteWithFilesAsync(w.Huda, question, "SECRET-ANSWER", [TestFile.Image()]);
        await GetAsync(father, $"{conversations}/{question}");
        await ReportAsync(r, father);
        JsonElement offer = await GetAsync(w.Huda, $"{conversations}/activity-requests/offer?studentId={w.Student}");
        JsonElement asked = await SendAsync(w.Huda, HttpMethod.Post, $"{conversations}/activity-requests", new
        {
            studentId = w.Student, title = "أنشطة", activities = new[] { new { sourceId = offer.GetProperty("activities")[0].GetProperty("sourceId").GetGuid() } }, message = "SECRET-ASK",
        }, HttpStatusCode.Created);
        await ConversationTestBase.PostFormAsync(
            father, $"{conversations}/{Id(asked)}/activities/{Id(asked.GetProperty("activityRequest").GetProperty("activities")[0])}/done", [("note", "SECRET-DONE")], [TestFile.Image()],
            HttpStatusCode.Created);
        await DrainOutboxAsync();
        await WithdrawAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();
    }

    /// <summary>A published report with a comment and an internal note on an objective, which the father opened and asked about.</summary>
    private static async Task ReportAsync(Recording r, HttpClient father)
    {
        await ShowAsync(r.Huda, r.Iep, "Progress");
        JsonElement looks = Own(r.Iep, Looks);
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);
        await ReadAsync(TryNoteAsync(r.Mohamed, draft, looks, "SECRET-TEAM"));
        await ReadAsync(TryCommentAsync(r.Huda, draft, "SECRET-SKILL", looks));
        JsonElement report = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, draft, "SECRET-LETTER"))));
        await GetAsync(father, MyReport(r.World.Student, report));
        await SendAsync(
            father, HttpMethod.Post, "/api/v1/conversations/report-discussions", new { reportId = Id(report), message = "SECRET-REPLY" }, HttpStatusCode.Created);
        JsonElement request = await SendAsync(
            father, HttpMethod.Post, "/api/v1/conversations/report-requests", new { studentId = r.World.Student, note = "SECRET-NOTE" }, HttpStatusCode.Created);
        await SendAsync(r.Huda, HttpMethod.Post, $"/api/v1/conversations/{Id(request)}/reports", new { reportId = Id(report) }, HttpStatusCode.Created);
    }

    private async Task EnrolAsync(SectionWorld w)
    {
        SchoolWorld school = await SchoolWorld.CreateAsync(w.Ahmed, Riyadh, Jeddah);
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
    }

    private static async Task<JsonElement> UploadAsync(HttpClient client, string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using MultipartFormDataContent form = new() { { new ByteArrayContent(Pdf), "file", "سالم.pdf" } };
        return await ReadAsync(expected == HttpStatusCode.Created ? client.PostAsync(TestApi.Url(url), form) : client.PutAsync(TestApi.Url(url), form), expected);
    }

    // ---- the search

    private string[] Stored() => Directory.Exists(Factory.FilesFolder) ? Directory.GetFiles(Factory.FilesFolder, "*", SearchOption.AllDirectories) : [];

    /// <summary>The tables with a row that holds the text in any column, also as JSON escapes it.</summary>
    private async Task<string[]> FindAsync(string text)
    {
        string escaped = JsonSerializer.Serialize(text)[1..^1];
        List<string> found = [];
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        foreach (string table in await TablesAsync(connection))
        {
            await using NpgsqlCommand command = new($"select exists (select 1 from {table} t where position(@text in t::text) > 0 or position(@escaped in t::text) > 0)", connection);
            command.Parameters.AddWithValue("text", text);
            command.Parameters.AddWithValue("escaped", escaped);
            if ((bool)(await command.ExecuteScalarAsync())!)
            {
                found.Add(table.Replace("\"", "", StringComparison.Ordinal));
            }
        }

        return [.. found];
    }

    private static async Task<string[]> TablesAsync(NpgsqlConnection connection)
    {
        await using NpgsqlCommand command = new("""
            select array_agg(format('%I.%I', table_schema, table_name) order by table_schema, table_name) from information_schema.tables
            where table_type = 'BASE TABLE' and table_schema not in ('pg_catalog', 'information_schema')
            """, connection);
        return (string[])(await command.ExecuteScalarAsync())!;
    }

    /// <summary>The student, the father, and what the modules made for them.</summary>
    private async Task<Guid[]> IdsOfAsync(Guid student)
    {
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new("""
            with plans as (select "Id" from iep.ieps where "StudentId" = @id union select "IepId" from iep.iep_deletions where "StudentId" = @id),
                talks as (select "Id" from conversations.conversations where "StudentId" = @id),
                diagnoses as (select "Id" from diagnosis.educational_diagnoses where "StudentId" = @id)
            select array(select @id
                union select "UserId" from students.student_guardians where "StudentId" = @id
                union select "Id" from plans union select "Id" from talks union select "Id" from diagnoses
                union select "Id" from iep.iep_objectives where "IepId" in (select "Id" from plans)
                union select "Id" from iep.progress_reports where "IepId" in (select "Id" from plans)
                union select s."Id" from iep.iep_sessions s join iep.iep_session_services x on x."Id" = s."SessionServiceId" where x."IepId" in (select "Id" from plans)
                union select "Id" from conversations.messages where "ConversationId" in (select "Id" from talks)
                union select "Id" from diagnosis.sections where "EducationalDiagnosisId" in (select "Id" from diagnoses)
                union select "Id" from diagnosis.medical_diagnoses where "StudentId" = @id
                union select "Id" from diagnosis.referrals where "StudentId" = @id)
            """, connection);
        command.Parameters.AddWithValue("id", student);
        return (Guid[])(await command.ExecuteScalarAsync())!;
    }
}
