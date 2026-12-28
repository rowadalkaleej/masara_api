using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>What a guardian or the staff add to the diagnosis of an applicant is a change of the file, however far from the student it hangs. And a guardian whose
/// account went with another child has no name any more where they did something: the page still opens. Salem is an applicant with a father and an aunt.</summary>
public sealed class LastChangeTests(ApiFactory factory) : DiagnosisTestBase(factory)
{
    private const string Ended = Students + "/ended-periods";
    private const string AuntsPhone = "0505550161";
    private static readonly string[] Everything = ["Rest", "Medical"];

    [Fact]
    public async Task AFileOnADiagnosis_KeepsTheApplicantForAnotherYear()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        await Factory.AgeEverythingAsync();
        Assert.Equal([w.Student], await EndedAsync(w.Ahmed));

        // The file names the diagnosis, and only that names the student.
        using MultipartFormDataContent form = new() { { new StringContent("Report"), "kind" }, { new ByteArrayContent(Pdf), "file", "file.pdf" } };
        await ReadAsync(w.Huda.PostAsync(TestApi.Url($"{Diagnosis}/medical-diagnoses/{Id(record)}/files"), form), HttpStatusCode.Created);

        Assert.Empty(await EndedAsync(w.Ahmed));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.period_not_ended",
            SendVersionedAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/erase", new { parts = Everything }, null));
        Assert.Equal(1L, await Factory.ScalarAsync<long>("select count(*) from diagnosis.medical_files"));
    }

    [Fact]
    public async Task WhatAnErasedGuardianSentAndOpened_IsStillThere_WithoutTheirName()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid aunt = (await FamilyTests.AddGuardianAsync(w.Ahmed, w.Student, new
        {
            parent = FamilyTests.Father("1000000161", AuntsPhone, "aunt161@parents.test"), link = new { relation = "Aunt", hasAccess = true },
        })).GetProperty("userId").GetGuid();
        using (HttpClient guardian = await GuardianAsync(AuntsPhone))
        {
            await ReadAsync(guardian.UploadAsync($"{Diagnosis}/my-children/{w.Student}/report-uploads", Pdf, "report.pdf"), HttpStatusCode.Created);
        }

        // She is the guardian of another child, and not of Salem any more.
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000091");
        await FamilyTests.AddGuardianAsync(w.Ahmed, other, new { userId = aunt, link = new { relation = "Aunt", hasAccess = true } });
        await SendAsync(w.Ahmed, HttpMethod.Delete, $"{Students}/{w.Student}/parents/{aunt}", null, HttpStatusCode.NoContent);
        await Factory.Services.EraseAsync(other, ErasureParts.All);
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from identity.users where \"Id\" = @id", ("id", aunt)));

        JsonElement waiting = Assert.Single((await SendAsync(w.Huda, HttpMethod.Get, $"{Diagnosis}/students/{w.Student}/report-uploads", null, HttpStatusCode.OK)).EnumerateArray());
        Assert.Equal(JsonValueKind.Null, waiting.GetProperty("uploadedBy").ValueKind);

        await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/report-uploads/{Id(waiting)}/accept",
            new { kind = "Report", newMedicalDiagnosis = new { diagnosisId = w.Catalog.Autism } }, Version(waiting)));
        JsonElement file = Assert.Single(Assert.Single(Records(await PageAsync(w.Huda, w.Student))).GetProperty("files").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, file.GetProperty("guardianUpload").GetProperty("uploadedBy").ValueKind);
        Assert.Equal(JsonValueKind.Object, file.GetProperty("guardianUpload").GetProperty("acceptedBy").ValueKind);

        // As if she had opened it while Salem was hers.
        await (await OpenAsync(w.Huda, Id(file))).Content.ReadAsByteArrayAsync();
        await Factory.ExecuteAsync("update diagnosis.medical_file_openings set \"OpenedBy\" = @aunt", ("aunt", aunt));
        Assert.All(await OpeningsAsync(w.Huda, Id(file)), o => Assert.Equal(JsonValueKind.Null, o.GetProperty("openedBy").ValueKind));
    }

    private static async Task<Guid[]> EndedAsync(HttpClient ahmed) =>
        [.. (await SendAsync(ahmed, HttpMethod.Get, Ended, null, HttpStatusCode.OK)).GetProperty("ended").EnumerateArray().Select(e => e.GetProperty("studentId").GetGuid())];
}
