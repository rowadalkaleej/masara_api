using System.Net;
using System.Text.Json;
using BuildingBlocks.Messaging;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>Erases a student as the guardian's request and the yearly run will: there is no endpoint yet.</summary>
public abstract class ErasureTestBase(ApiFactory factory) : AcceptanceBase(factory)
{
    protected const string Students = "/api/v1/students";

    protected static readonly Guid By = Guid.Parse("5b0f7a52-6e5f-4c0b-9d53-0d1f5cf5a001");

    protected async Task<Result<StudentErased>> TryEraseAsync(Guid student, ErasureParts parts, ErasureReason reason = ErasureReason.PeriodEnded)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandHandler<EraseStudentCommand, StudentErased>>()
            .HandleAsync(new EraseStudentCommand(student, parts, reason, By));
    }

    protected async Task<StudentErased> EraseAsync(Guid student, ErasureParts parts)
    {
        Result<StudentErased> result = await TryEraseAsync(student, parts);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        return result.Value!;
    }

    protected Task<long> CountAsync(string from, params (string Name, object Value)[] parameters) =>
        Factory.ScalarAsync<long>($"select count(*) from {from}", parameters);

    protected static Task SetStatusAsync(HttpClient client, Guid student, string status) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"{Students}/{student}/status", new { status }, HttpStatusCode.OK);

    private protected static async Task<Guid> EnrolAsync(HttpClient client, SchoolWorld w, Guid student) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA, startTermId = w.T1 }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    protected async Task<Guid> RegisterAsync(HttpClient client, string idNumber, string first = "سالم") =>
        (await StudentFileTests.RegisterWithGuardianAsync(client, Riyadh, await StudentFileTests.SaudiAsync(client), idNumber, first)).GetProperty("id").GetGuid();

    /// <summary>With the father of the student who has <paramref name="brothersId"/>, and so in the same family.</summary>
    protected async Task<Guid> RegisterBrotherAsync(HttpClient client, string idNumber, string brothersId) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Post, Students, new
        {
            branchId = Riyadh,
            student = StudentFileTests.Student(await StudentFileTests.SaudiAsync(client), idNumber, "فهد"),
            guardians = new[] { StudentFileTests.GuardianFor(brothersId) },
        }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    /// <summary>A student who was enrolled in Grade 1 and left.</summary>
    private protected async Task<Guid> LeaverAsync(HttpClient client, SchoolWorld w, string idNumber)
    {
        Guid student = await RegisterAsync(client, idNumber);
        await EnrolAsync(client, w, student);
        await SetStatusAsync(client, student, "Graduated");
        return student;
    }
}
