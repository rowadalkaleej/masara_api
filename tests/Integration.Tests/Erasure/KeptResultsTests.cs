using System.Net;
using System.Text.Json;
using BuildingBlocks.Erasure;
using BuildingBlocks.Files;
using BuildingBlocks.Jobs;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SharedKernel;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>The results that stay for analysis, who keeps an account, and an erasure that does not get to its end.</summary>
public sealed class KeptResultsTests(ApiFactory factory) : ErasureTestBase(factory)
{
    // ---- too rare: fewer than 5 students of the year who share the traits

    [Fact]
    public async Task WithFiveAlike_TheResultsStayAsTheyAre_AndTheCountsByGradeDoNotChange()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1500000100");
        for (int i = 1; i <= 4; i++)
        {
            await EnrolAsync(ahmed, w, await RegisterAsync(ahmed, $"150000010{i}"));
        }

        await MarkAsync(ahmed, w, student, 87.5m);
        await EraseAsync(student, ErasureParts.All);

        JsonElement kept = await RowAsync("select row_to_json(s)::text from students.anonymous_students s");
        Assert.Equal((0, "الرياض"), (kept.GetProperty("Broadness").GetInt32(), kept.GetProperty("City").GetString()));
        JsonElement year = await RowAsync("select row_to_json(e)::text from students.anonymous_enrolments e");
        Assert.Equal((w.Year, w.G1, Riyadh),
            (year.GetProperty("AcademicYearId").GetGuid(), year.GetProperty("GradeId").GetGuid(), year.GetProperty("BranchId").GetGuid()));
        Assert.Equal(year.GetProperty("AgeFrom").GetInt32(), year.GetProperty("AgeTo").GetInt32());
        Assert.Equal(1, await CountAsync("students.anonymous_marks where \"Mark\" = 87.5 and \"MaxMark\" = 100 and \"SubjectId\" = @math and \"TermSequence\" = 3", ("math", w.Math)));
        Assert.Equal(1, await CountAsync("students.anonymous_year_results where \"Average\" = 91"));
        Assert.Equal(5, await CountAsync("""
            (select "GradeId" from students.enrolments union all select "GradeId" from students.anonymous_enrolments) e where "GradeId" = @grade
            """, ("grade", w.G1)));
    }

    [Fact]
    public async Task AnUnusualCity_GoesAlone()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1500000110");
        await Factory.ExecuteAsync("update students.students set \"AddressCity\" = 'أبها' where \"Id\" = @id", ("id", student));
        for (int i = 1; i <= 4; i++)
        {
            await EnrolAsync(ahmed, w, await RegisterAsync(ahmed, $"150000011{i}"));
        }

        await EraseAsync(student, ErasureParts.Rest);

        Assert.Equal(1, await CountAsync("""
            students.anonymous_students s join students.anonymous_enrolments e on e."AnonymousStudentId" = s."Id" where s."City" is null and s."Broadness" = 1 and e."GradeId" is not null
            """));
    }

    [Fact]
    public async Task WithFewerThanFiveInTheYear_NoneOfTheTraitsStays()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1500000120");

        await EraseAsync(student, ErasureParts.Rest);

        Assert.Equal(1, await CountAsync("""
            students.anonymous_students s join students.anonymous_enrolments e on e."AnonymousStudentId" = s."Id"
            where s."City" is null and s."Broadness" = 6 and e."GradeId" is null and e."StageId" is null and e."ProgramId" is null and e."AgeFrom" is null and e."AgeTo" is null
            """));
    }

    // ---- accounts

    [Fact]
    public async Task AGuardian_KeepsTheAccount_WhileThereIsAnotherChildOrARoleOfTheStaff()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid first = await RegisterAsync(ahmed, "1500000130");
        Guid second = await RegisterBrotherAsync(ahmed, "1500000131", "1500000130");
        Guid father = await Factory.ScalarAsync<Guid>("select \"UserId\" from students.student_guardians where \"StudentId\" = @id", ("id", first));
        Guid teacher = await CreateUserAsync(ahmed, "mother", "teacher", Jeddah);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{second}/parents",
            new { userId = teacher, link = new { relation = "Mother", hasAccess = true } }, HttpStatusCode.Created);

        await EraseAsync(first, ErasureParts.All);
        Assert.Equal(1, await CountAsync("identity.users where \"Id\" = @id and \"Email\" = 'g1500000130@parents.test'", ("id", father)));

        await EraseAsync(second, ErasureParts.All);
        Assert.Equal(0, await CountAsync("identity.users where \"Id\" = @id", ("id", father)));
        using HttpClient mother = await SignInNewUserAsync("mother", Jeddah);
        Assert.Equal(1, await CountAsync("identity.users where \"Id\" = @id", ("id", teacher)));
    }

    [Fact]
    public async Task AGuardianWhoWasTakenOffTheStudentEarlier_GoesToo()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1500000160");
        Guid aunt = (await FamilyTests.AddGuardianAsync(ahmed, student, new
        {
            parent = FamilyTests.Father("1000000161", "0505550161", "aunt161@parents.test"), link = new { relation = "Aunt", hasAccess = true },
        })).GetProperty("userId").GetGuid();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Students}/{student}/parents/{aunt}", null, HttpStatusCode.NoContent);

        StudentErased erased = await EraseAsync(student, ErasureParts.All);

        Assert.Equal(0, await CountAsync("identity.users where \"Id\" = @id", ("id", aunt)));
        Assert.Equal(2, erased.Recipients.Count(r => r.Kind == RecipientKind.Guardian));
    }

    // ---- an erasure that does not get to its end

    [Fact]
    public async Task AStudentWhoComesBackMeanwhile_IsNotErased()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1500000170");
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlTransaction rival = await connection.BeginTransactionAsync();
        await using (NpgsqlCommand comesBack = new("update students.students set \"Status\" = (select \"Status\" from students.students where \"Id\" = @other) where \"Id\" = @id", connection, rival))
        {
            Guid active = await RegisterAsync(ahmed, "1500000171");
            await SetStatusAsync(ahmed, active, "Active");
            comesBack.Parameters.AddWithValue("id", student);
            comesBack.Parameters.AddWithValue("other", active);
            await comesBack.ExecuteNonQueryAsync();
        }

        Task<Result<StudentErased>> erasing = TryEraseAsync(student, ErasureParts.All);
        for (int i = 0; await Factory.WaitingRequestsAsync() == 0; i++)
        {
            Assert.True(i < 200 && !erasing.IsCompleted, "The erasure did not wait for the student.");
            await Task.Delay(50);
        }

        await rival.CommitAsync();
        Assert.Equal("students.erasure.student_active", (await erasing).Error.Code);
        Assert.Equal(1, await CountAsync("students.students where \"Id\" = @id and \"FamilyId\" is not null", ("id", student)));
    }

    [Fact]
    public async Task AFailureInTheLastModule_LeavesEverything_AndASecondRunFinishes()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1500000140");
        string before = await StudentRowsAsync(student);
        await using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped<IStudentEraser, BrokenEraser>()));

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.Services.TryEraseAsync(student, ErasureParts.All));
        Assert.Equal(before, await StudentRowsAsync(student));
        foreach (string table in new[] { "erasures", "anonymous_students", "files_to_delete" })
        {
            Assert.Equal(0, await CountAsync($"students.{table}"));
        }

        await EraseAsync(student, ErasureParts.All);
        Assert.Equal(0, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
        Assert.Equal(1, await CountAsync("students.anonymous_students"));
    }

    [Fact]
    public async Task AFileThatCannotBeDeleted_IsTriedAgain()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1500000150");
        using (MultipartFormDataContent form = new() { { new ByteArrayContent(TestApi.Png), "file", "photo.png" } })
        {
            Assert.Equal(HttpStatusCode.OK, (await ahmed.PutAsync(TestApi.Url($"{Students}/{student}/photo"), form)).StatusCode);
        }

        string key = await Factory.ScalarAsync<string>("select \"PhotoKey\" from students.students where \"Id\" = @id", ("id", student));
        IFileStorage files = Factory.Services.GetRequiredService<IFileStorage>();
        BrokenStorage broken = new(files);
        await using (WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IFileStorage>(broken))))
        {
            Assert.True((await host.Services.TryEraseAsync(student, ErasureParts.Rest)).IsSuccess);
        }

        Assert.Equal(1, await CountAsync("students.files_to_delete where \"StorageKey\" = @key", ("key", key)));
        Assert.True(await IsStoredAsync(files, key));

        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == "students.erased-files").RunAsync(CancellationToken.None);
        }

        Assert.Equal(0, await CountAsync("students.files_to_delete"));
        Assert.False(await IsStoredAsync(files, key));
    }

    private static async Task<bool> IsStoredAsync(IFileStorage files, string key)
    {
        StoredFile? file = await files.OpenReadAsync(key);
        if (file is not null)
        {
            await file.Content.DisposeAsync();
        }

        return file is not null;
    }

    private async Task<JsonElement> RowAsync(string sql) => JsonElement.Parse(await Factory.ScalarAsync<string>(sql));

    private Task<string> StudentRowsAsync(Guid student) => Factory.ScalarAsync<string>("""
        select concat(row_to_json(s), (select json_agg(g) from students.student_guardians g where g."StudentId" = s."Id"),
            (select json_agg(e) from students.enrolments e where e."StudentId" = s."Id"), (select count(*) from identity.users),
            (select count(*) from shared.audit_logs where new_values is not null)) from students.students s where s."Id" = @id
        """, ("id", student));

    /// <summary>A mark in the final of Math and an average of 91, as if they were entered and published.</summary>
    private async Task MarkAsync(HttpClient ahmed, SchoolWorld w, Guid student, decimal mark)
    {
        JsonElement scale = await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{w.G1Math}/scale", new
        {
            maxMark = 100, passMark = 60, components = new[] { new { termSequence = 3, nameAr = "نهائي", nameEn = "Final", maxMark = 100 } },
        }, HttpStatusCode.OK);
        await Factory.ExecuteAsync("""
            insert into students.subject_scores ("Id", "StudentId", "EnrolmentId", "GradeSubjectId", "TermId", "ComponentId", "Mark", "IsAbsent", "IsExempt", "Status", "EnteredAt")
            select gen_random_uuid(), "StudentId", "Id", @subject, @term, @component, @mark, false, false, 1, now() from students.enrolments where "StudentId" = @student;
            insert into students.year_results ("Id", "StudentId", "EnrolmentId", "AcademicYearId", "Average", "Status")
            select gen_random_uuid(), "StudentId", "Id", "AcademicYearId", 91, 1 from students.enrolments where "StudentId" = @student;
            """, ("student", student), ("subject", w.G1Math), ("term", w.T3), ("component", scale.GetProperty("components")[0].GetProperty("id").GetGuid()), ("mark", mark));
    }

    /// <summary>The last module, failing.</summary>
    private sealed class BrokenEraser : IStudentEraser
    {
        public int Order => 100;

        public Task EraseAsync(StudentErasure erasure, CancellationToken ct) => throw new InvalidOperationException("Broken by the test.");
    }

    private sealed class BrokenStorage(IFileStorage files) : IFileStorage
    {
        public Task<string> SaveAsync(Stream content, string contentType, CancellationToken ct = default) => files.SaveAsync(content, contentType, ct);

        public Task<StoredFile?> OpenReadAsync(string key, CancellationToken ct = default) => files.OpenReadAsync(key, ct);

        public Task DeleteAsync(string key, CancellationToken ct = default) => throw new IOException("Broken by the test.");
    }
}
