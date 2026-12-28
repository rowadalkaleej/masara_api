using System.Net;
using System.Text.Json;
using Integration.Tests.Students;
using SharedKernel;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>What goes of the student file, and what stays (masara_docs, ADR 1).</summary>
public sealed class StudentErasureTests(ApiFactory factory) : ErasureTestBase(factory)
{
    [Fact]
    public async Task AStudentAtTheSchool_IsNotErased()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1500000001");
        await SetStatusAsync(ahmed, student, "Active");

        Result<StudentErased> refused = await TryEraseAsync(student, ErasureParts.All, ErasureReason.Request);
        Assert.Equal("students.erasure.student_active", refused.Error.Code);
        Assert.Equal(0, await CountAsync("students.erasures"));
        Assert.Equal("students.students.not_found", (await TryEraseAsync(Guid.NewGuid(), ErasureParts.All)).Error.Code);
    }

    [Fact]
    public async Task TheRest_LeavesOnlyWhatSaysWhoseTheMedicalRecordsAre()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1500000002");

        StudentErased erased = await EraseAsync(student, ErasureParts.Rest);

        using var row = JsonDocument.Parse(await Factory.ScalarAsync<string>(
            "select row_to_json(s)::text from students.students s where \"Id\" = @id", ("id", student)));
        // A new column of a student fails here until somebody says whether it stays.
        Assert.Equal(
            [
                "BranchId", "CreatedAt", "DateOfBirth", "FamilyNameAr", "FamilyNameEn", "FatherNameAr", "FatherNameEn", "FirstNameAr", "FirstNameEn",
                "FullNameAr", "FullNameEn", "Gender", "GrandfatherNameAr", "GrandfatherNameEn", "HasAttended", "Id", "IdNumber", "IdType", "LastLeftAt", "LeftAt",
                "NationalityId", "Status", "StudentNumber",
            ],
            row.RootElement.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null).Select(p => p.Name).Order(StringComparer.Ordinal));
        foreach (string table in new[] { "enrolments", "student_guardians", "student_previous_schools", "year_results", "subject_scores", "subject_term_levels" })
        {
            Assert.Equal(0, await CountAsync($"students.{table} where \"StudentId\" = @id", ("id", student)));
        }

        Assert.Equal(1, await CountAsync("""
            students.erasures where "Id" = @id and "StudentId" = @student and "Rest" and not "Medical" and "Reason" = 'PeriodEnded' and "ErasedBy" = @by
            """, ("id", erased.Id), ("student", student), ("by", Erasing.By)));
    }

    [Fact]
    public async Task TheMedicalPart_GoesOnlyAfterTheRest_AndTakesTheStudentAlong()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1500000003");

        Assert.Equal("students.erasure.rest_first", (await TryEraseAsync(student, ErasureParts.Medical)).Error.Code);
        await EraseAsync(student, ErasureParts.Rest);
        await EraseAsync(student, ErasureParts.Medical);

        Assert.Equal(0, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
        Assert.Equal(2, await CountAsync("students.erasures where \"StudentId\" = @id", ("id", student)));
    }

    [Fact]
    public async Task ASibling_KeepsTheirDataAndTheFamily_UntilTheLastOneGoes()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1500000004");
        Guid sibling = await RegisterBrotherAsync(ahmed, "1500000005", "1500000004");
        Guid family = await Factory.ScalarAsync<Guid>("select \"FamilyId\" from students.students where \"Id\" = @id", ("id", sibling));
        string before = await SiblingAsync(sibling);

        await EraseAsync(student, ErasureParts.All);
        Assert.Equal(before, await SiblingAsync(sibling));
        Assert.Equal(1, await CountAsync("students.families where \"Id\" = @id", ("id", family)));

        await EraseAsync(sibling, ErasureParts.Rest);
        Assert.Equal(0, await CountAsync("students.families where \"Id\" = @id", ("id", family)));
    }

    private Task<string> SiblingAsync(Guid student) => Factory.ScalarAsync<string>("""
        select concat(row_to_json(s), (select json_agg(g) from students.student_guardians g where g."StudentId" = s."Id")) from students.students s where s."Id" = @id
        """, ("id", student));
}
