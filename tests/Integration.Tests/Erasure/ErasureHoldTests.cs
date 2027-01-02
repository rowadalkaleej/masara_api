using System.Net;
using System.Text.Json;
using SharedKernel;
using Students.Contracts.Erasure;

namespace Integration.Tests.Erasure;

/// <summary>While a court case or a complaint is open, nothing erases the student, whichever way it is tried (masara_docs, ADR 1).</summary>
public sealed class ErasureHoldTests(ApiFactory factory) : ErasureRequestTestBase(factory)
{
    [Fact]
    public async Task OnlyTheOrganizationAdministrator_PlacesAndLiftsAHold_AlsoOnAnActiveStudent()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1710000001");
        await SetStatusAsync(sara, student, "Active");

        Assert.Equal(HttpStatusCode.Forbidden, (await PlaceHoldAsync(sara, student)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.GetAsync(TestApi.Url(Holds))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PlaceHoldAsync(ahmed, student, reason: null)).StatusCode);
        await Factory.SetNameEnAsync(ApiFactory.Ahmed, "Ahmed in English");
        JsonElement hold = await OkAsync(PlaceHoldAsync(ahmed, student, "Complaint", "شكوى من ولي الأمر"), HttpStatusCode.Created);
        Assert.Equal("Ahmed in English", hold.GetProperty("placedByNameEn").GetString());
        Assert.Equal((student, "Complaint", "شكوى من ولي الأمر"),
            (hold.GetProperty("studentId").GetGuid(), hold.GetProperty("reason").GetString(), hold.GetProperty("note").GetString()));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_holds.already_on_hold", PlaceHoldAsync(ahmed, student));
        Assert.Equal(1, (await GetAsync(ahmed, Holds)).GetArrayLength());

        Assert.Equal(HttpStatusCode.Forbidden, (await LiftHoldAsync(sara, student)).StatusCode);
        await OkAsync(LiftHoldAsync(ahmed, student), HttpStatusCode.NoContent);
        Assert.Equal(0, (await GetAsync(ahmed, $"{Holds}?studentId={student}")).GetArrayLength());
        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.erasure_holds.not_found", LiftHoldAsync(ahmed, student));
        Assert.Equal(1, await CountAsync("students.erasure_holds where \"StudentId\" = @id and \"LiftedBy\" is not null", ("id", student)));
    }

    [Fact]
    public async Task WhileItStands_NoWayErasesTheStudent_AndOnceItIsLiftedBothDo()
    {
        using HttpClient ahmed = await AhmedAsync();
        (Guid asked, Guid ended) = (await DueAsync(ahmed, "1710000002"), await DueAsync(ahmed, "1710000003"));
        Guid request = await RecordAsync(ahmed, asked);
        foreach (Guid student in new[] { asked, ended })
        {
            await OkAsync(PlaceHoldAsync(ahmed, student), HttpStatusCode.Created);
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.on_hold", ApproveAsync(ahmed, request));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.on_hold", EraseEndedAsync(ahmed, ended, Rest));
        // The command itself, for whoever sends it one day.
        Result<StudentErased> refused = await TryEraseAsync(ended, ErasureParts.All);
        Assert.Equal("students.erasure.on_hold", refused.Error.Code);
        await AssertUntouchedAsync(asked);
        await AssertUntouchedAsync(ended);

        foreach (Guid student in new[] { asked, ended })
        {
            await OkAsync(LiftHoldAsync(ahmed, student), HttpStatusCode.NoContent);
        }

        await OkAsync(ApproveAsync(ahmed, request));
        await OkAsync(EraseEndedAsync(ahmed, ended, Rest));
    }

    /// <summary>The hold is saved but not committed when the erasure starts: the erasure waits, and then finds it.</summary>
    [Theory]
    [InlineData("request")]
    [InlineData("period")]
    public async Task AnErasureSentWhileAHoldIsPlaced_IsRefused(string way)
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await DueAsync(ahmed, "1710000004");
        Guid request = way == "request" ? await RecordAsync(ahmed, student) : Guid.Empty;

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.students where \"Id\" = @id for update", [("id", student)],
            () => PlaceHoldAsync(ahmed, student),
            () => way == "request" ? ApproveAsync(ahmed, request) : EraseEndedAsync(ahmed, student, Rest));

        Assert.Equal(HttpStatusCode.Created, responses[0].StatusCode);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.on_hold", Task.FromResult(responses[1]));
        await AssertUntouchedAsync(student);
    }

    [Fact]
    public async Task AHoldPlacedWhileTheStudentIsErased_FindsNobody()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await DueAsync(ahmed, "1710000005", "10 years 2 days");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.students where \"Id\" = @id for update", [("id", student)],
            () => EraseEndedAsync(ahmed, student, Both), () => PlaceHoldAsync(ahmed, student));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.students.not_found", Task.FromResult(responses[1]));
        Assert.Equal(0, await CountAsync("students.erasure_holds"));
    }

    [Fact]
    public async Task TwoHoldsAtOnce_LeaveOne()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1710000006");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.students where \"Id\" = @id for update", [("id", student)],
            () => PlaceHoldAsync(ahmed, student), () => PlaceHoldAsync(ahmed, student));

        Assert.Equal(HttpStatusCode.Created, responses[0].StatusCode);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_holds.already_on_hold", Task.FromResult(responses[1]));
        Assert.Equal(1, await CountAsync("students.erasure_holds"));
    }

    private async Task<Guid> DueAsync(HttpClient ahmed, string idNumber, string leftAgo = "5 years 2 days")
    {
        Guid student = await RegisterAsync(ahmed, idNumber);
        await SetStatusAsync(ahmed, student, "Withdrawn");
        await LeftAgoAsync(student, leftAgo);
        return student;
    }
}
