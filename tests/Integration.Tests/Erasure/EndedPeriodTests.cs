using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Erasure;

/// <summary>The students whose data was kept long enough, and erasing them after a confirmation (masara_docs, ADR 1). This is the second way to an
/// erasure.</summary>
public sealed class EndedPeriodTests(ApiFactory factory) : ErasureRequestTestBase(factory)
{
    /// <summary>They have not left, so no period of theirs has begun.</summary>
    [Fact]
    public async Task ASuspendedStudent_IsNotOnTheList_AndIsNotErased()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await RegisterAsync(ahmed, "1720000099");
        await Suspending.SuspendAsync(ahmed, student);

        JsonElement ended = await GetAsync(ahmed, Ended);

        Assert.DoesNotContain(student, (Guid[])[.. StudentsIn(ended, "ended"), .. StudentsIn(ended, "onHold"), .. StudentsIn(ended, "withoutDay")]);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.student_active", EraseEndedAsync(ahmed, student, Rest));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.student_active", ApproveAsync(ahmed, await RecordAsync(ahmed, student)));
    }

    [Fact]
    public async Task TheList_SaysWhichPeriodEnded_AndWhatGoes()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid five = await LeftAsync(ahmed, "1720000001", "5 years 2 days");
        Guid ten = await LeftAsync(ahmed, "1720000002", "10 years 2 days");
        Guid held = await LeftAsync(ahmed, "1720000003", "5 years 2 days");
        await OkAsync(PlaceHoldAsync(ahmed, held), HttpStatusCode.Created);
        Guid unknown = await LeftAsync(ahmed, "1720000004", "5 years 2 days");
        await Factory.ExecuteAsync("update students.students set \"LeftAt\" = null where \"Id\" = @id", ("id", unknown));
        await LeftAsync(ahmed, "1720000005", "5 years -2 days");
        Guid back = await LeftAsync(ahmed, "1720000006", "5 years 2 days");
        await SetStatusAsync(ahmed, back, "Active");

        JsonElement list = await GetAsync(ahmed, Ended);

        var ended = list.GetProperty("ended").EnumerateArray().ToDictionary(e => e.GetProperty("studentId").GetGuid());
        Assert.Equal(new[] { five, ten }.Order(), ended.Keys.Order());
        Assert.Equal("Rest", ended[five].GetProperty("period").GetString());
        Assert.Equal(Rest, Strings(ended[five].GetProperty("parts")));
        Assert.Equal("Medical", ended[ten].GetProperty("period").GetString());
        Assert.Equal(Both, Strings(ended[ten].GetProperty("parts")));
        Assert.Equal([held], StudentsIn(list, "onHold"));
        Assert.Equal([unknown], StudentsIn(list, "withoutDay"));
        await AssertUntouchedAsync(five);
    }

    [Fact]
    public async Task ConfirmingErasesWhatTheListSaid_AndTheMedicalRecordsComeUpAgainAfter10Years()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await LeaverAsync(ahmed, w, "1720000010");
        await LeftAgoAsync(student, "5 years 2 days");

        JsonElement erased = await OkAsync(EraseEndedAsync(ahmed, student, Rest));
        Assert.Equal(Rest, Strings(erased.GetProperty("parts")));
        Assert.Equal("Guardian", Assert.Single(erased.GetProperty("recipients").EnumerateArray()).GetProperty("kind").GetString());
        Assert.Equal(1, await CountAsync("students.erasures where \"StudentId\" = @id and \"Reason\" = 'PeriodEnded' and \"ErasedBy\" is not null", ("id", student)));
        Assert.Empty(StudentsIn(await GetAsync(ahmed, Ended), "ended"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.period_not_ended", EraseEndedAsync(ahmed, student, Rest));

        await LeftAgoAsync(student, "10 years 2 days");
        Assert.Equal(Medical, Strings(Assert.Single((await GetAsync(ahmed, Ended)).GetProperty("ended").EnumerateArray()).GetProperty("parts")));
        await OkAsync(EraseEndedAsync(ahmed, student, Medical));
        Assert.Equal(0, await CountAsync("students.students where \"Id\" = @id", ("id", student)));
    }

    // ---- what stops it

    [Fact]
    public async Task APeriodThatHasNotEnded_OrIsNotKnown_ErasesNothing()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid soon = await LeftAsync(ahmed, "1720000020", "5 years -2 days");
        Guid unknown = await LeftAsync(ahmed, "1720000021", "5 years 2 days");
        await Factory.ExecuteAsync("update students.students set \"LeftAt\" = null where \"Id\" = @id", ("id", unknown));
        Guid applicant = await RegisterAsync(ahmed, "1720000022");

        foreach (Guid student in new[] { soon, unknown, applicant })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.period_not_ended", EraseEndedAsync(ahmed, student, Rest));
            await AssertUntouchedAsync(student);
        }
    }

    [Fact]
    public async Task OtherPartsThanTheListSays_EraseNothing()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await LeftAsync(ahmed, "1720000023", "5 years 2 days");

        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.parts_changed", EraseEndedAsync(ahmed, student, Both));
        Assert.Equal(HttpStatusCode.BadRequest, (await EraseEndedAsync(ahmed, student, ["Everything"])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await EraseEndedAsync(ahmed, student, [])).StatusCode);
        await AssertUntouchedAsync(student);
    }

    [Fact]
    public async Task AStudentWhoCameBack_IsNotErased()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await LeftAsync(ahmed, "1720000024", "5 years 2 days");
        await SetStatusAsync(ahmed, student, "Active");
        // Even with a day that should not be there any more.
        await LeftAgoAsync(student, "5 years 2 days");

        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.student_active", EraseEndedAsync(ahmed, student, Rest));
        await AssertUntouchedAsync(student);
    }

    [Fact]
    public async Task OnlyTheOrganizationAdministrator_SeesTheListAndErases()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient platform = await AdminAsync();
        Guid student = await LeftAsync(ahmed, "1720000025", "5 years 2 days");

        foreach (HttpClient other in new[] { sara, platform })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(TestApi.Url(Ended))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await EraseEndedAsync(other, student, Rest)).StatusCode);
        }

        await AssertUntouchedAsync(student);
    }

    [Fact]
    public async Task AnOpenRequest_IsDecidedFirst()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await LeftAsync(ahmed, "1720000026", "5 years 2 days");
        Guid request = await RecordAsync(ahmed, student);

        Assert.True(Assert.Single((await GetAsync(ahmed, Ended)).GetProperty("ended").EnumerateArray()).GetProperty("hasOpenRequest").GetBoolean());
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure_requests.open", EraseEndedAsync(ahmed, student, Rest));
        await AssertUntouchedAsync(student);

        await OkAsync(RefuseAsync(ahmed, request));
        await OkAsync(EraseEndedAsync(ahmed, student, Rest));
    }

    // ---- two at the same moment

    [Fact]
    public async Task TwoErasuresAtOnce_EraseOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await LeftAsync(ahmed, "1720000034", "5 years 2 days");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.students where \"Id\" = @id for update", [("id", student)],
            () => EraseEndedAsync(ahmed, student, Rest), () => EraseEndedAsync(ahmed, student, Rest));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.erasure.period_not_ended", Task.FromResult(responses[1]));
        Assert.Equal(1, await CountAsync("students.erasures where \"StudentId\" = @id", ("id", student)));
    }

    // ---- the settings

    [Fact]
    public async Task ThePeriodsAreSettings_AndTheMedicalOneIsNotShorter()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid student = await LeftAsync(ahmed, "1720000040", "3 years 2 days");
        Assert.Empty(StudentsIn(await GetAsync(ahmed, Ended), "ended"));

        Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(ahmed, "students.dataKeeping.years/global", 0)).StatusCode);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "configuration.value.dependency", SetAsync(ahmed, "students.dataKeeping.medicalYears/global", 4));
        Assert.Equal(HttpStatusCode.OK, (await SetAsync(ahmed, "students.dataKeeping.years/global", 3)).StatusCode);
        Assert.Equal([student], StudentsIn(await GetAsync(ahmed, Ended), "ended"));
    }

    // ---- once a year

    [Fact]
    public async Task TheOrganizationAdministrators_AreToldOnceAYear_AlsoWhenTwoRunsCollide()
    {
        using HttpClient ahmed = await AhmedAsync();
        await LeftAsync(ahmed, "1720000050", "5 years 2 days");

        await Task.WhenAll(RunJobAsync("students.ended-periods"), RunJobAsync("students.ended-periods"));
        await RunJobAsync("students.ended-periods");
        await Factory.ProcessOutboxAsync();
        Assert.Equal(1, await ToldAsync());
        Assert.Equal(1, await CountAsync("notifications.deliveries d join notifications.notifications n on n.\"Id\" = d.\"NotificationId\" where n.\"TemplateKey\" = 'students.erasure_periods_ended'"));

        Factory.Clock.Advance(TimeSpan.FromDays(366));
        await RunJobAsync("students.ended-periods");
        await Factory.ProcessOutboxAsync();
        Assert.Equal(2, await ToldAsync());
    }

    [Fact]
    public async Task WithNobodyOnTheList_NobodyIsToldThatYear()
    {
        using HttpClient ahmed = await AhmedAsync();
        await RunJobAsync("students.ended-periods");
        await LeftAsync(ahmed, "1720000051", "5 years 2 days");
        await RunJobAsync("students.ended-periods");
        await Factory.ProcessOutboxAsync();
        Assert.Equal(0, await ToldAsync());
    }

    private async Task<long> ToldAsync() => await CountAsync(
        "notifications.notifications where \"TemplateKey\" = 'students.erasure_periods_ended' and \"Link\" = '/students/erasure?tab=ended' and \"UserId\" = @user",
        ("user", await Factory.UserIdAsync(ApiFactory.Ahmed)));

    private async Task<Guid> LeftAsync(HttpClient client, string idNumber, string ago)
    {
        Guid student = await RegisterAsync(client, idNumber);
        await SetStatusAsync(client, student, "Withdrawn");
        await LeftAgoAsync(student, ago);
        return student;
    }
}
