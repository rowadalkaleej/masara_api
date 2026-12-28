using System.Globalization;
using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Erasure;

/// <summary>The data of an applicant who never enrolled goes a year after the last change of their file (masara_docs, ADR 1). Where it is not sure that somebody is
/// one, or when the last change was, nothing is offered.</summary>
public sealed class ApplicantPeriodTests(ApiFactory factory) : ErasureRequestTestBase(factory)
{
    [Fact]
    public async Task AnApplicant_GoesWhollyAYearAfterTheLastChange_AndAnyChangeStartsTheYearAgain()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1720000030");
        await AssertNotDueAsync(ahmed, student);

        await Factory.AgeEverythingAsync();
        JsonElement due = Assert.Single((await GetAsync(ahmed, Ended)).GetProperty("ended").EnumerateArray());
        Assert.Equal((student, "Applicant"), (due.GetProperty("studentId").GetGuid(), due.GetProperty("period").GetString()));
        Assert.Equal(Both, Strings(due.GetProperty("parts")));

        // It has no time of its own, so only the audit log says when.
        Guid school = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/previous-schools", new { schoolName = "مدرسة تجريبية" }, HttpStatusCode.Created))
            .GetProperty("id").GetGuid();
        await AssertNotDueAsync(ahmed, student);

        // Taking it off leaves no row that says when.
        await Factory.AgeEverythingAsync();
        Assert.Equal([student], StudentsIn(await GetAsync(ahmed, Ended), "ended"));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Students}/{student}/previous-schools/{school}", null, HttpStatusCode.NoContent);
        await AssertNotDueAsync(ahmed, student);

        await Factory.AgeEverythingAsync();
        await OkAsync(EraseEndedAsync(ahmed, student, Both));
        Assert.Equal(0, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
    }

    /// <summary>The erasure clears what says when the last change was. The day that the person was told still holds.</summary>
    [Fact]
    public async Task AnApplicantWhoseRestWasErasedOnRequest_KeepsTheDayOfTheMedicalRecords()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1720000031");
        JsonElement erased = (await OkAsync(ApproveAsync(ahmed, await RecordAsync(ahmed, student)))).GetProperty("erased");
        Assert.Equal(Text(Today.AddYears(1)), erased.GetProperty("medicalKeptUntil").GetString());
        await Factory.ExecuteAsync("update students.students set \"CreatedAt\" = \"CreatedAt\" - interval '2 years'");
        Assert.Empty(StudentsIn(await GetAsync(ahmed, Ended), "ended"));

        await Factory.AgeEverythingAsync();
        Assert.Equal(Medical, Strings(Assert.Single((await GetAsync(ahmed, Ended)).GetProperty("ended").EnumerateArray()).GetProperty("parts")));
    }

    /// <summary>Active without an enrolment, and an applicant again since: the medical records of such a student must stay 10 years.</summary>
    [Fact]
    public async Task AFormerStudentWhoAppliesAgain_IsListedApart_AndNoPeriodErasesThem()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1720000033");
        foreach (string status in new[] { "Active", "Withdrawn", "Applicant" })
        {
            await SetStatusAsync(ahmed, student, status);
        }

        await Factory.AgeEverythingAsync();
        JsonElement list = await GetAsync(ahmed, Ended);
        Assert.Empty(StudentsIn(list, "ended"));
        JsonElement apart = Assert.Single(list.GetProperty("withoutDay").EnumerateArray());
        Assert.Equal((student, "Applicant", Text(Today.AddYears(-2))),
            (apart.GetProperty("studentId").GetGuid(), apart.GetProperty("status").GetString(), apart.GetProperty("lastLeftOn").GetString()));
        foreach (string[] parts in new[] { Rest, Both })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.period_not_ended", EraseEndedAsync(ahmed, student, parts));
        }

        await AssertUntouchedAsync(student);

        // On request the rest goes, and the medical records stay without a day.
        Guid request = await RecordAsync(ahmed, student);
        JsonElement preview = await GetAsync(ahmed, $"{Requests}/{request}/preview");
        Assert.Equal(Rest, Strings(preview.GetProperty("goes")));
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("medicalKeptUntil").ValueKind);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.parts_changed", ApproveAsync(ahmed, request, parts: Both));
        await OkAsync(ApproveAsync(ahmed, request));
        await Factory.AgeEverythingAsync();
        Assert.Empty(StudentsIn(await GetAsync(ahmed, Ended), "ended"));
        Assert.Equal(1, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
    }

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task AssertNotDueAsync(HttpClient ahmed, Guid student)
    {
        Assert.Empty(StudentsIn(await GetAsync(ahmed, Ended), "ended"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.period_not_ended", EraseEndedAsync(ahmed, student, Both));
        Assert.Equal(1, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
    }
}
