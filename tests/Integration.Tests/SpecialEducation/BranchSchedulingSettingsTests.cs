using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Education.Contracts;
using Iep.Contracts;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// What a branch's schedule needs before any week is built: school days, days off, school day length, Rooms and
/// absences of teachers and specialists. Huda is a Supervisor of Riyadh, Layla the Head Supervisor, Noura a teacher in
/// Riyadh, Mohamed a specialist in Riyadh and Dammam.
/// </summary>
public sealed class BranchSchedulingSettingsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Supervisor = "branch_special_education_supervisor";
    private const string HeadSupervisor = "special_education_supervisor";

    private static readonly string[] SundayToThursday = ["sunday", "monday", "tuesday", "wednesday", "thursday"];
    private static readonly string[] SupervisorOnly = ["education.branch_calendar.manage", "iep.absences.manage", "iep.class_schedules.manage", "iep.rooms.manage"];

    // ---------------------------------------------------------------- school days

    [Fact]
    public async Task ANewBranch_HasSchoolDaysSundayToThursday_AndItsSupervisorChangesThem()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid branch = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/organization/branches",
            new { nameAr = "فرع جديد", nameEn = "New branch", code = "NEW", city = "Riyadh" }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await CreateUserAsync(ahmed, "huda", Supervisor, branch, Riyadh);
        using HttpClient huda = await SignInNewUserAsync("huda", branch);

        Assert.Equal(SundayToThursday, SchoolDays(await SettingsAsync(huda, branch)));

        await SchoolWorld.SetSchoolDaysAsync(huda, branch, "saturday", "Monday", "SUNDAY", "monday");

        Assert.Equal(["sunday", "monday", "saturday"], SchoolDays(await SettingsAsync(huda, branch)));
        Assert.Equal(SundayToThursday, SchoolDays(await SettingsAsync(huda, Riyadh)));
    }

    [Fact]
    public async Task SchoolDays_NeedAtLeastOneRealDay()
    {
        using HttpClient huda = await HudaAsync();
        string url = $"{SchoolWorld.CalendarSettings(Riyadh)}/school-days";

        foreach (object body in new object[] { new { }, new { days = Array.Empty<string>() }, new { days = new[] { "Someday" } }, new { days = new[] { "1" } } })
        {
            await RefusedFieldAsync(huda, HttpMethod.Put, url, body, "days");
        }

        Assert.Equal(SundayToThursday, SchoolDays(await SettingsAsync(huda, Riyadh)));
    }

    // ---------------------------------------------------------------- school day length

    [Fact]
    public async Task TheSchoolDayLength_IsNotSetAtFirst_AndIsAboveZero()
    {
        using HttpClient huda = await HudaAsync();
        string url = $"{SchoolWorld.CalendarSettings(Riyadh)}/school-day-length";
        Assert.Equal(JsonValueKind.Null, (await SettingsAsync(huda, Riyadh)).GetProperty("schoolDayMinutes").ValueKind);

        foreach (object body in new object[] { new { }, new { minutes = 0 }, new { minutes = -30 }, new { minutes = 1441 } })
        {
            await RefusedFieldAsync(huda, HttpMethod.Put, url, body, "minutes");
        }

        Assert.Equal(JsonValueKind.Null, (await SettingsAsync(huda, Riyadh)).GetProperty("schoolDayMinutes").ValueKind);

        await SchoolWorld.SetSchoolDayLengthAsync(huda, Riyadh, 360);

        JsonElement settings = await SettingsAsync(huda, Riyadh);
        Assert.Equal(360, settings.GetProperty("schoolDayMinutes").GetInt32());
        Assert.Equal(SundayToThursday, SchoolDays(settings));
    }

    [Fact]
    public async Task TwoSupervisorsEditingTheSameSettings_DoNotOverwriteEachOther()
    {
        using HttpClient huda = await HudaAsync();
        HttpResponseMessage read = await huda.GetAsync(TestApi.Url(SchoolWorld.CalendarSettings(Riyadh)));
        string etag = read.Headers.ETag!.Tag;
        await SchoolWorld.SetSchoolDayLengthAsync(huda, Riyadh, 300);

        using HttpRequestMessage stale = new(HttpMethod.Put, TestApi.Url($"{SchoolWorld.CalendarSettings(Riyadh)}/school-day-length"))
        {
            Content = JsonContent.Create(new { minutes = 420 }),
        };
        stale.Headers.TryAddWithoutValidation("If-Match", etag);

        Assert.Equal("common.concurrency_conflict", await (await huda.SendAsync(stale)).CodeAsync());
        Assert.Equal(300, (await SettingsAsync(huda, Riyadh)).GetProperty("schoolDayMinutes").GetInt32());
    }

    // ---------------------------------------------------------------- days off

    [Fact]
    public async Task ASupervisor_AddsListsAndRemovesDaysOff()
    {
        using HttpClient huda = await HudaAsync();
        Assert.Empty((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray());

        Guid eid = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة العيد", "2027-03-09", "2027-03-13");
        Guid national = await SchoolWorld.AddDayOffAsync(huda, Riyadh, " اليوم الوطني ", "2026-09-23");

        JsonElement[] days = [.. (await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray()];
        Assert.Equal([national, eid], days.Select(Id));
        Assert.Equal(("اليوم الوطني", SchoolWorld.DayOffEn), (days[0].GetProperty("nameAr").GetString(), days[0].GetProperty("nameEn").GetString()));
        Assert.Equal("2026-09-23", days[0].GetProperty("startDate").GetString());
        Assert.Equal("2026-09-23", days[0].GetProperty("endDate").GetString());
        Assert.Equal("2027-03-13", days[1].GetProperty("endDate").GetString());
        Assert.Equal([eid], (await ListAsync(huda, $"{SchoolWorld.DaysOff(Riyadh)}?from=2027-03-12&to=2027-04-01")).EnumerateArray().Select(Id));

        await SchoolWorld.SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{national}", null, HttpStatusCode.NoContent);

        Assert.Equal([eid], (await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray().Select(Id));
        await SchoolWorld.SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{national}", null, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ADayOff_WithoutANameOrADate_IsRefused()
    {
        using HttpClient huda = await HudaAsync();
        string url = SchoolWorld.TimeOff(Riyadh);

        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { wholeBranch = true, nameEn = "Day off", startDate = "2026-09-23" }, "nameAr");
        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { wholeBranch = true, nameAr = "  ", nameEn = "Day off", startDate = "2026-09-23" }, "nameAr");
        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { wholeBranch = true, nameAr = "إجازة", startDate = "2026-09-23" }, "nameEn");
        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { wholeBranch = true, nameAr = "إجازة", nameEn = " ", startDate = "2026-09-23" }, "nameEn");
        await RefusedFieldAsync(
            huda, HttpMethod.Post, url, new { wholeBranch = true, nameAr = "إجازة", nameEn = new string('n', 201), startDate = "2026-09-23" }, "nameEn");
        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { wholeBranch = true, nameAr = "اليوم الوطني", nameEn = "Day off" }, "startDate");
        await RefusedFieldAsync(huda, HttpMethod.Post, url,
            new { wholeBranch = true, nameAr = "اليوم الوطني", nameEn = "Day off", startDate = "2026-09-23", endDate = "2026-09-22" }, "endDate");

        Assert.Empty((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray());
    }

    [Fact]
    public async Task ADate_HasOneDayOffInABranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        await SchoolWorld.AddDayOffAsync(layla, Riyadh, "إجازة العيد", "2027-03-09", "2027-03-13");

        HttpResponseMessage refused = await layla.PostAsJsonAsync(TestApi.Url(SchoolWorld.TimeOff(Riyadh)),
            new { wholeBranch = true, nameAr = "يوم آخر", nameEn = "Day off", startDate = "2027-03-13" });

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("education.days_off.overlap", await refused.CodeAsync());
        await SchoolWorld.AddDayOffAsync(layla, Jeddah, "يوم آخر", "2027-03-13");
    }

    [Fact]
    public async Task TwoDaysOffOfOneDate_AddedAtOnce_GiveOneDayOff()
    {
        using HttpClient huda = await HudaAsync();
        Task<HttpResponseMessage> Add(string startDate, string endDate) =>
            huda.PostAsJsonAsync(TestApi.Url(SchoolWorld.TimeOff(Riyadh)), new { wholeBranch = true, nameAr = "إجازة", nameEn = "Day off", startDate, endDate });

        // Several times, as two requests do not meet in the database at the same point each time.
        for (int month = 1; month <= 10; month++)
        {
            HttpResponseMessage[] responses = await Task.WhenAll(
                Add($"2027-{month:00}-10", $"2027-{month:00}-12"), Add($"2027-{month:00}-12", $"2027-{month:00}-14"));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            HttpResponseMessage refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("education.days_off.overlap", await refused.CodeAsync());
            Assert.Equal(month, (await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).GetArrayLength());
        }
    }

    [Fact]
    public async Task ADayOff_WaitsForAnotherOfItsBranch_AndNotForOneOfAnotherBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        await using DbContext rival = new(new DbContextOptionsBuilder().UseNpgsql(Factory.ConnectionString).Options);
        await using IDbContextTransaction adding = await rival.Database.BeginTransactionAsync();
        await rival.Database.LockAsync("education.days_off", Jeddah, CancellationToken.None);

        await SchoolWorld.AddDayOffAsync(layla, Riyadh, "إجازة", "2027-03-13").WaitAsync(TimeSpan.FromSeconds(30));
        Task<Guid> inJeddah = SchoolWorld.AddDayOffAsync(layla, Jeddah, "إجازة", "2027-03-13");
        for (int i = 0; await Factory.WaitingRequestsAsync() == 0; i++)
        {
            Assert.True(i < 200 && !inJeddah.IsCompleted, "The request did not wait for the other one.");
            await Task.Delay(50);
        }

        await adding.CommitAsync();
        await inJeddah;
    }

    [Fact]
    public async Task ASupervisor_ChangesTheNamesAndTheDatesOfADayOff()
    {
        using HttpClient huda = await HudaAsync();
        JsonElement added = (await SchoolWorld.SendAsync(huda, HttpMethod.Post, SchoolWorld.TimeOff(Riyadh),
            new { wholeBranch = true, nameAr = "العيد", nameEn = "العيد", startDate = "2027-03-09", endDate = "2027-03-13" }, HttpStatusCode.Created)).GetProperty("dayOff");
        JsonElement listed = Assert.Single((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray());
        Assert.Equal(Version(added), Version(listed));

        // Some of the new days are its own, and it gets shorter at the other end.
        using HttpResponseMessage changed = await ChangeDayOffAsync(
            huda, Id(added), new { nameAr = " عيد الفطر ", nameEn = " Eid ", startDate = "2027-03-11", endDate = "2027-03-15" }, Version(added));

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        JsonElement item = await changed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal($"\"{Version(item)}\"", changed.Headers.ETag!.Tag);
        Assert.NotEqual(Version(added), Version(item));
        Assert.Equal(
            (Id(added), "عيد الفطر", "Eid", "2027-03-11", "2027-03-15"),
            (Id(item), item.GetProperty("nameAr").GetString(), item.GetProperty("nameEn").GetString(), item.GetProperty("startDate").GetString(),
                item.GetProperty("endDate").GetString()));
        Assert.Equal(item.GetRawText(), Assert.Single((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray()).GetRawText());

        // Without an end date it is the one day.
        JsonElement oneDay = await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{SchoolWorld.DaysOff(Riyadh)}/{Id(added)}",
            new { nameAr = "عيد الفطر", nameEn = "Eid", startDate = "2027-03-12" }, HttpStatusCode.OK);
        Assert.Equal("2027-03-12", oneDay.GetProperty("endDate").GetString());
        Assert.False((await DayAsync(Riyadh, new(2027, 3, 11))).IsDayOff);
    }

    [Fact]
    public async Task ADayOff_IsNotChangedToOneThatCannotBeAdded()
    {
        using HttpClient huda = await HudaAsync();
        Guid eid = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة العيد", "2027-03-09", "2027-03-13");
        await SchoolWorld.AddDayOffAsync(huda, Riyadh, "يوم التأسيس", "2027-02-22");
        string before = (await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).GetRawText();
        string url = $"{SchoolWorld.DaysOff(Riyadh)}/{eid}";

        await RefusedFieldAsync(huda, HttpMethod.Put, url, new { nameAr = " ", nameEn = "Eid", startDate = "2027-03-09" }, "nameAr");
        await RefusedFieldAsync(huda, HttpMethod.Put, url, new { nameAr = "العيد", startDate = "2027-03-09" }, "nameEn");
        await RefusedFieldAsync(huda, HttpMethod.Put, url, new { nameAr = "العيد", nameEn = new string('n', 201), startDate = "2027-03-09" }, "nameEn");
        await RefusedFieldAsync(huda, HttpMethod.Put, url, new { nameAr = "العيد", nameEn = "Eid" }, "startDate");
        await RefusedFieldAsync(huda, HttpMethod.Put, url, new { nameAr = "العيد", nameEn = "Eid", startDate = "2027-03-09", endDate = "2027-03-08" }, "endDate");
        using HttpResponseMessage overlap = await ChangeDayOffAsync(
            huda, eid, new { nameAr = "العيد", nameEn = "Eid", startDate = "2027-02-20", endDate = "2027-02-22" }, null);
        Assert.Equal((HttpStatusCode.Conflict, "education.days_off.overlap"), (overlap.StatusCode, await overlap.CodeAsync()));

        Assert.Equal(before, (await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).GetRawText());
    }

    [Fact]
    public async Task ADayOffThatSomebodyElseChangedOrRemoved_IsNotOverwritten()
    {
        using HttpClient huda = await HudaAsync();
        Guid eid = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة العيد", "2027-03-09");
        uint read = Version(Assert.Single((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray()));
        object theirs = new { nameAr = "العيد", nameEn = "Eid", startDate = "2027-03-10" };
        using HttpResponseMessage first = await ChangeDayOffAsync(huda, eid, theirs, read);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        object mine = new { nameAr = "إجازة", nameEn = "Holiday", startDate = "2027-03-09" };
        using HttpResponseMessage stale = await ChangeDayOffAsync(huda, eid, mine, read);
        Assert.Equal((HttpStatusCode.Conflict, "common.concurrency_conflict"), (stale.StatusCode, await stale.CodeAsync()));
        Assert.Equal("Eid", Assert.Single((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray()).GetProperty("nameEn").GetString());

        await SchoolWorld.SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{eid}", null, HttpStatusCode.NoContent);
        using HttpResponseMessage gone = await ChangeDayOffAsync(huda, eid, mine, read);
        Assert.Equal((HttpStatusCode.NotFound, "education.days_off.not_found"), (gone.StatusCode, await gone.CodeAsync()));
    }

    // What a change and a removal decide on is read after the lock of the branch.

    [Fact]
    public async Task ADayOffChangedTwiceAtOnce_FromOneVersion_IsChangedOnce()
    {
        using HttpClient huda = await HudaAsync();
        Guid eid = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة العيد", "2027-03-09");
        uint read = Version(Assert.Single((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray()));

        HttpResponseMessage[] responses = await SendInTurnAsync(
            () => ChangeDayOffAsync(huda, eid, new { nameAr = "الأول", nameEn = "First", startDate = "2027-03-10" }, read),
            () => ChangeDayOffAsync(huda, eid, new { nameAr = "الثاني", nameEn = "Second", startDate = "2027-03-11" }, read));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, "common.concurrency_conflict"), (responses[1].StatusCode, await responses[1].CodeAsync()));
        Assert.Equal("First", Assert.Single((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray()).GetProperty("nameEn").GetString());
    }

    [Fact]
    public async Task ADayOffChangedTwiceAtOnce_WithoutAVersion_HasWhatTheSecondSays()
    {
        using HttpClient huda = await HudaAsync();
        Guid eid = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة العيد", "2027-03-09");

        HttpResponseMessage[] responses = await SendInTurnAsync(
            () => ChangeDayOffAsync(huda, eid, new { nameAr = "الأول", nameEn = "First", startDate = "2027-03-10" }, null),
            () => ChangeDayOffAsync(huda, eid, new { nameAr = "الثاني", nameEn = "Second", startDate = "2027-03-11" }, null));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], responses.Select(r => r.StatusCode));
        Assert.Equal("Second", Assert.Single((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray()).GetProperty("nameEn").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADayOffChangedAndRemovedAtOnce_IsGone(bool removedFirst)
    {
        using HttpClient huda = await HudaAsync();
        Guid eid = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة العيد", "2027-03-09");
        Task<HttpResponseMessage> ChangeAsync() => ChangeDayOffAsync(huda, eid, new { nameAr = "العيد", nameEn = "Eid", startDate = "2027-03-10" }, null);
        Task<HttpResponseMessage> RemoveAsync() => huda.DeleteAsync(TestApi.Url($"{SchoolWorld.DaysOff(Riyadh)}/{eid}"));

        HttpResponseMessage[] responses = removedFirst ? await SendInTurnAsync(RemoveAsync, ChangeAsync) : await SendInTurnAsync(ChangeAsync, RemoveAsync);

        Assert.Equal(
            removedFirst ? [HttpStatusCode.NoContent, HttpStatusCode.NotFound] : [HttpStatusCode.OK, HttpStatusCode.NoContent], responses.Select(r => r.StatusCode));
        Assert.Empty((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray());
    }

    [Fact]
    public async Task TwoDaysOffChangedToOneDateAtOnce_LeaveItToOneOfThem()
    {
        using HttpClient huda = await HudaAsync();
        Guid first = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "الأول", "2026-12-01");
        Guid second = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "الثاني", "2026-12-02");

        // Several times, as two requests do not meet in the database at the same point each time.
        for (int month = 1; month <= 10; month++)
        {
            HttpResponseMessage[] responses = await Task.WhenAll(
                ChangeDayOffAsync(huda, first, new { nameAr = "الأول", nameEn = "First", startDate = $"2027-{month:00}-10", endDate = $"2027-{month:00}-12" }, null),
                ChangeDayOffAsync(huda, second, new { nameAr = "الثاني", nameEn = "Second", startDate = $"2027-{month:00}-12", endDate = $"2027-{month:00}-14" }, null));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Equal("education.days_off.overlap", await Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict).CodeAsync());
        }
    }

    /// <summary>The day on which it became off: what was off already keeps its own, and a day that was off before and is so again gets a new one.</summary>
    [Fact]
    public async Task EachDayOfADayOff_SaysSinceWhenItIsOff()
    {
        using HttpClient huda = await HudaAsync();
        DateTimeOffset added = Factory.Clock.GetUtcNow();
        Guid eid = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة العيد", "2027-03-10", "2027-03-12");

        DateTimeOffset longer = await ChangedAsync("2027-03-08", "2027-03-14");
        await AssertSinceAsync((8, longer), (9, longer), (10, added), (12, added), (13, longer), (14, longer), (15, null));

        DateTimeOffset longest = await ChangedAsync("2027-03-08", "2027-03-15");
        await AssertSinceAsync((8, longer), (11, added), (14, longer), (15, longest));

        // Other names change nothing about it.
        await ChangedAsync("2027-03-08", "2027-03-15", "Eid al-Fitr");
        await AssertSinceAsync((8, longer), (11, added), (14, longer), (15, longest));

        await ChangedAsync("2027-03-08", "2027-03-11");
        DateTimeOffset again = await ChangedAsync("2027-03-08", "2027-03-13");
        await AssertSinceAsync((8, longer), (11, added), (12, again), (13, again), (14, null));

        async Task<DateTimeOffset> ChangedAsync(string start, string end, string nameEn = "Eid")
        {
            Factory.Clock.Advance(TimeSpan.FromMinutes(1));
            DateTimeOffset now = Factory.Clock.GetUtcNow();
            using HttpResponseMessage changed = await ChangeDayOffAsync(huda, eid, new { nameAr = "العيد", nameEn, startDate = start, endDate = end }, null);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            return now;
        }

        async Task AssertSinceAsync(params (int Day, DateTimeOffset? Since)[] expected)
        {
            foreach ((int day, DateTimeOffset? since) in expected)
            {
                DateTimeOffset? found = (await DayAsync(Riyadh, new(2027, 3, day))).DayOffSince;
                Assert.Equal(since is null, found is null);
                Assert.True(since is null || (found - since)!.Value.Duration() < TimeSpan.FromSeconds(30), $"March {day} is off since {found}, not {since}.");
            }
        }
    }

    [Fact]
    public async Task ADayOffAddedWhileAnotherIsBeingSaved_IsRefusedByTheDatabase()
    {
        using HttpClient huda = await HudaAsync();

        // The other one takes no lock, so only the constraint is left.
        HttpResponseMessage refused = await Factory.SendWhileAnotherCommitsAsync(
            """
            insert into education.days_off ("Id", "BranchId", "NameAr", "NameEn", "StartDate", "EndDate", "CreatedAt")
            values (gen_random_uuid(), @branch, 'إجازة', 'Day off', '2027-01-10', '2027-01-12', now())
            """,
            [("branch", Riyadh)],
            () => huda.PostAsJsonAsync(TestApi.Url(SchoolWorld.TimeOff(Riyadh)), new { wholeBranch = true, nameAr = "إجازة", nameEn = "Day off", startDate = "2027-01-12" }));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("education.days_off.overlap", await refused.CodeAsync());
    }

    // ---------------------------------------------------------------- Rooms

    [Fact]
    public async Task ANewBranch_HasNoRooms_AndARoomHasANameAndAnActiveMarkOnly()
    {
        using HttpClient huda = await HudaAsync();
        Assert.Empty((await ListAsync(huda, SchoolWorld.Rooms(Riyadh))).EnumerateArray());

        Guid id = await SchoolWorld.AddRoomAsync(huda, Riyadh, " غرفة النطق ");

        JsonElement room = Assert.Single((await ListAsync(huda, SchoolWorld.Rooms(Riyadh))).EnumerateArray());
        Assert.Equal(id, Id(room));
        Assert.Equal("غرفة النطق", room.GetProperty("name").GetString());
        Assert.True(room.GetProperty("isActive").GetBoolean());
        Assert.Equal(["id", "isActive", "name", "version"], room.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

        await RefusedFieldAsync(huda, HttpMethod.Post, SchoolWorld.Rooms(Riyadh), new { name = " " }, "name");
        HttpResponseMessage taken = await huda.PostAsJsonAsync(TestApi.Url(SchoolWorld.Rooms(Riyadh)), new { name = "غرفة النطق" });
        Assert.Equal("iep.rooms.name_taken", await taken.CodeAsync());
    }

    [Fact]
    public async Task ARoom_IsRenamedAndDeactivated_NeverDeleted()
    {
        using HttpClient huda = await HudaAsync();
        Guid speech = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Speech");
        Guid motor = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Motor");
        string rooms = SchoolWorld.Rooms(Riyadh);

        await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{rooms}/{speech}", new { name = "Speech 1" }, HttpStatusCode.OK);
        Assert.Equal("Speech 1", (await ListAsync(huda, $"{rooms}/{speech}")).GetProperty("name").GetString());
        await RefusedFieldAsync(huda, HttpMethod.Put, $"{rooms}/{speech}", new { name = "" }, "name");

        // The name is taken, whatever its case.
        Assert.Equal("iep.rooms.name_taken",
            await (await huda.PostAsJsonAsync(TestApi.Url(rooms), new { name = "SPEECH 1" })).CodeAsync());
        Assert.Equal("iep.rooms.name_taken",
            await (await huda.PutAsJsonAsync(TestApi.Url($"{rooms}/{motor}"), new { name = "speech 1" })).CodeAsync());

        await SchoolWorld.DeactivateRoomAsync(huda, Riyadh, speech);

        // Not offered when choosing; still found by id and in the full list, marked inactive.
        Assert.Equal([motor], (await ListAsync(huda, $"{rooms}/lookup")).EnumerateArray().Select(Id));
        JsonElement kept = await ListAsync(huda, $"{rooms}/{speech}");
        Assert.Equal("Speech 1", kept.GetProperty("name").GetString());
        Assert.False(kept.GetProperty("isActive").GetBoolean());
        Assert.False((await ListAsync(huda, rooms)).EnumerateArray().Single(r => Id(r) == speech).GetProperty("isActive").GetBoolean());

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await huda.DeleteAsync(TestApi.Url($"{rooms}/{motor}"))).StatusCode);
        Assert.Equal("iep.rooms.name_taken_inactive",
            await (await huda.PostAsJsonAsync(TestApi.Url(rooms), new { name = "Speech 1" })).CodeAsync());
    }

    [Fact]
    public async Task ADeactivatedRoom_IsActivatedAgain_AndIsTheSameRoom()
    {
        using HttpClient huda = await HudaAsync();
        string rooms = SchoolWorld.Rooms(Riyadh);
        Guid speech = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Speech");
        await SchoolWorld.DeactivateRoomAsync(huda, Riyadh, speech);
        Assert.Empty((await ListAsync(huda, $"{rooms}/lookup")).EnumerateArray());

        await SchoolWorld.ActivateRoomAsync(huda, Riyadh, speech);
        await SchoolWorld.ActivateRoomAsync(huda, Riyadh, speech);

        JsonElement room = Assert.Single((await ListAsync(huda, rooms)).EnumerateArray());
        Assert.Equal(speech, Id(room));
        Assert.True(room.GetProperty("isActive").GetBoolean());
        Assert.Equal([speech], (await ListAsync(huda, $"{rooms}/lookup")).EnumerateArray().Select(Id));
        await using (AsyncServiceScope services = Factory.Services.CreateAsyncScope())
        {
            Assert.Equal([new RoomSummary(speech, "Speech")],
                await services.ServiceProvider.GetRequiredService<IBranchResources>().GetActiveRoomsAsync(Riyadh));
        }

        JsonElement unknown = await SchoolWorld.SendAsync(huda, HttpMethod.Post, $"{rooms}/{Guid.NewGuid()}/activate", null, HttpStatusCode.NotFound);
        Assert.Equal("iep.rooms.not_found", unknown.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ADeactivatedRoom_KeepsItsName_AndTheAnswerSaysWhichRoomToActivate()
    {
        using HttpClient huda = await HudaAsync();
        Guid speech = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Speech");
        await SchoolWorld.DeactivateRoomAsync(huda, Riyadh, speech);

        foreach (string name in new[] { "Speech", " SPEECH " })
        {
            await RefusedForDeactivatedRoomAsync(
                await huda.PostAsJsonAsync(TestApi.Url(SchoolWorld.Rooms(Riyadh)), new { name }), speech, "Speech");
        }

        await SchoolWorld.ActivateRoomAsync(huda, Riyadh, speech);
        JsonElement room = Assert.Single((await ListAsync(huda, SchoolWorld.Rooms(Riyadh))).EnumerateArray());
        Assert.Equal(speech, Id(room));
        Assert.True(room.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task ARoom_IsNotRenamedToTheNameOfAnother_WhicheverOfTheTwoIsDeactivated()
    {
        using HttpClient huda = await HudaAsync();
        string rooms = SchoolWorld.Rooms(Riyadh);
        Guid speech = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Speech");
        Guid motor = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Motor");
        await SchoolWorld.DeactivateRoomAsync(huda, Riyadh, speech);

        await RefusedForDeactivatedRoomAsync(
            await huda.PutAsJsonAsync(TestApi.Url($"{rooms}/{motor}"), new { name = "speech" }), speech, "Speech");
        HttpResponseMessage taken = await huda.PutAsJsonAsync(TestApi.Url($"{rooms}/{speech}"), new { name = "MOTOR" });
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("iep.rooms.name_taken", await taken.CodeAsync());

        // Its own name in another case is no clash, and the name it leaves can be used.
        await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{rooms}/{motor}", new { name = "MOTOR" }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{rooms}/{speech}", new { name = "SPEECH" }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(huda, HttpMethod.Put, $"{rooms}/{speech}", new { name = "Old speech" }, HttpStatusCode.OK);
        await SchoolWorld.AddRoomAsync(huda, Riyadh, "Speech");
    }

    [Fact]
    public async Task ARoomName_IsFreeInAnotherBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        await SchoolWorld.AddRoomAsync(layla, Riyadh, "Speech");
        Guid motor = await SchoolWorld.AddRoomAsync(layla, Riyadh, "Motor");
        await SchoolWorld.DeactivateRoomAsync(layla, Riyadh, motor);

        await SchoolWorld.AddRoomAsync(layla, Jeddah, "Speech");
        await SchoolWorld.AddRoomAsync(layla, Jeddah, "Motor");
    }

    [Fact]
    public async Task TwoRoomsOfOneName_AddedAtOnce_GiveOneRoom()
    {
        using HttpClient huda = await HudaAsync();
        Task<HttpResponseMessage> Add(string name) => huda.PostAsJsonAsync(TestApi.Url(SchoolWorld.Rooms(Riyadh)), new { name });

        HttpResponseMessage[] responses = await Task.WhenAll(Add("Speech"), Add("SPEECH"));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        HttpResponseMessage refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("iep.rooms.name_taken", await refused.CodeAsync());
        Assert.Single((await ListAsync(huda, SchoolWorld.Rooms(Riyadh))).EnumerateArray());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ARoomNameTakenAtTheSameMoment_IsRefusedByWhoHoldsIt(bool holderIsActive, bool renaming)
    {
        using HttpClient huda = await HudaAsync();
        string rooms = SchoolWorld.Rooms(Riyadh);
        Guid motor = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Motor");
        var holder = Guid.NewGuid();

        HttpResponseMessage refused = await Factory.SendWhileAnotherCommitsAsync(
            """insert into iep.rooms ("Id", "BranchId", "Name", "IsActive", "CreatedAt") values (@id, @branch, 'Speech', @active, now())""",
            [("id", holder), ("branch", Riyadh), ("active", holderIsActive)],
            () => renaming
                ? huda.PutAsJsonAsync(TestApi.Url($"{rooms}/{motor}"), new { name = "SPEECH" })
                : huda.PostAsJsonAsync(TestApi.Url(rooms), new { name = "SPEECH" }));

        if (holderIsActive)
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("iep.rooms.name_taken", await refused.CodeAsync());
        }
        else
        {
            await RefusedForDeactivatedRoomAsync(refused, holder, "Speech");
        }

        Assert.Equal(["Motor", "Speech"], (await ListAsync(huda, rooms)).EnumerateArray().Select(r => r.GetProperty("name").GetString()));
    }

    // ---------------------------------------------------------------- absences

    [Fact]
    public async Task ASupervisor_MarksATeacherAbsent_ListsAndRemovesAbsences()
    {
        (HttpClient huda, SchoolWorld w) = await HudaInTheSchoolAsync();
        using HttpClient client = huda;

        // Who can be chosen: the teachers and the specialists of the branch.
        JsonElement offered = await ListAsync(huda, $"{SchoolWorld.Absences(Riyadh)}/teachers");
        Assert.Equal(new[] { w.Noura, await Factory.UserIdAsync(ApiFactory.Mohamed) }.Order(), offered.GetProperty("items").EnumerateArray().Select(Id).Order());
        JsonElement choice = offered.GetProperty("items").EnumerateArray().Single(c => Id(c) == w.Noura);
        Assert.Equal("نورة", choice.GetProperty("fullName").GetString());

        Guid range = await SchoolWorld.MarkAbsentAsync(huda, Riyadh, w.Noura, "2027-01-10", "2027-01-12");
        Guid day = await SchoolWorld.MarkAbsentAsync(huda, Riyadh, w.Noura, "2027-01-04");

        JsonElement[] absences = [.. (await ListAsync(huda, SchoolWorld.Absences(Riyadh))).EnumerateArray()];
        Assert.Equal([day, range], absences.Select(Id));
        Assert.Equal(w.Noura, absences[0].GetProperty("teacherId").GetGuid());
        Assert.Equal("نورة", absences[0].GetProperty("teacherName").GetString());
        Assert.Equal("2027-01-04", absences[0].GetProperty("endDate").GetString());
        Assert.Equal("2027-01-12", absences[1].GetProperty("endDate").GetString());
        Assert.Equal([range], (await ListAsync(huda, $"{SchoolWorld.Absences(Riyadh)}?teacherId={w.Noura}&from=2027-01-12")).EnumerateArray().Select(Id));

        await SchoolWorld.SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{range}", null, HttpStatusCode.NoContent);
        Assert.Equal([day], (await ListAsync(huda, SchoolWorld.Absences(Riyadh))).EnumerateArray().Select(Id));
        await SchoolWorld.SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{range}", null, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ASupervisor_MarksASpecialistOfTheBranchAbsent()
    {
        using HttpClient huda = await HudaAsync();
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);

        JsonElement choice = Assert.Single((await ListAsync(huda, $"{SchoolWorld.Absences(Riyadh)}/teachers")).GetProperty("items").EnumerateArray());
        Assert.Equal(mohamed, Id(choice));

        Guid absence = await SchoolWorld.MarkAbsentAsync(huda, Riyadh, mohamed, "2027-01-11", "2027-01-12");

        JsonElement listed = Assert.Single((await ListAsync(huda, $"{SchoolWorld.Absences(Riyadh)}?teacherId={mohamed}")).EnumerateArray());
        Assert.Equal(absence, Id(listed));
        Assert.Equal(mohamed, listed.GetProperty("teacherId").GetGuid());
        Assert.Equal(choice.GetProperty("fullName").GetString(), listed.GetProperty("teacherName").GetString());

        // Mohamed is a specialist in Dammam too: the absence is Riyadh's only.
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        IBranchResources resources = services.ServiceProvider.GetRequiredService<IBranchResources>();
        Assert.True(await resources.IsTeacherAbsentAsync(Riyadh, mohamed, new(2027, 1, 12)));
        Assert.False(await resources.IsTeacherAbsentAsync(Riyadh, mohamed, new(2027, 1, 13)));
        Assert.False(await resources.IsTeacherAbsentAsync(Dammam, mohamed, new(2027, 1, 12)));
    }

    [Fact]
    public async Task ATeacherWhoIsAlsoASpecialist_IsOfferedOnce()
    {
        (HttpClient huda, SchoolWorld w) = await HudaInTheSchoolAsync();
        using HttpClient client = huda;
        using HttpClient ahmed = await AhmedAsync();
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, w.Noura, await Factory.RoleIdAsync("specialist"), Riyadh)).StatusCode);

        List<Guid> offered = [];
        foreach ((int page, int count) in new[] { (1, 1), (2, 1), (3, 0) })
        {
            JsonElement found = await ListAsync(huda, $"{SchoolWorld.Absences(Riyadh)}/teachers?page={page}&pageSize=1");
            Assert.Equal(2, found.GetProperty("totalCount").GetInt32());
            Assert.Equal(count, found.GetProperty("items").GetArrayLength());
            offered.AddRange(found.GetProperty("items").EnumerateArray().Select(Id));
        }

        Assert.Equal(new[] { w.Noura, await Factory.UserIdAsync(ApiFactory.Mohamed) }.Order(), offered.Order());
        await SchoolWorld.MarkAbsentAsync(huda, Riyadh, w.Noura, "2027-01-10");
    }

    [Fact]
    public async Task AnAbsence_NeedsATeacherOrSpecialistOfTheBranch_AndAnEndThatIsNotBeforeItsStart()
    {
        (HttpClient huda, SchoolWorld w) = await HudaInTheSchoolAsync();
        using HttpClient client = huda;
        string url = SchoolWorld.TimeOff(Riyadh);

        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { teacherId = w.Noura, startDate = "2027-01-10", endDate = "2027-01-09" }, "endDate");
        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { teacherId = w.Noura }, "startDate");

        // Sara teaches in Jeddah, not in Riyadh; Omar is a specialist in Jeddah; Salem is administrative staff in Riyadh.
        using HttpClient ahmed = await AhmedAsync();
        Guid sara = await Factory.UserIdAsync(ApiFactory.Sara);
        Guid omar = await CreateUserAsync(ahmed, "omar", "specialist", Jeddah);
        Guid salem = await CreateUserAsync(ahmed, "salem", "administrative_staff", Riyadh);
        Guid[] offered = [.. (await ListAsync(huda, $"{SchoolWorld.Absences(Riyadh)}/teachers")).GetProperty("items").EnumerateArray().Select(Id)];
        foreach (Guid other in new[] { sara, omar, salem })
        {
            Assert.DoesNotContain(other, offered);
            HttpResponseMessage refused = await huda.PostAsJsonAsync(TestApi.Url(url), new { teacherId = other, startDate = "2027-01-10" });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("iep.absences.not_teacher", await refused.CodeAsync());
        }

        Assert.Empty((await ListAsync(huda, SchoolWorld.Absences(Riyadh))).EnumerateArray());
    }

    [Fact]
    public async Task APerson_IsMarkedAbsentOncePerDayInABranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient layla = await SignInNewUserAsync("layla");
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid first = await SchoolWorld.MarkAbsentAsync(layla, Riyadh, mohamed, "2027-01-10", "2027-01-13");

        // The same days, over the start, over the end, inside, around, and the last day alone.
        (string Start, string? End)[] overlapping =
        [
            ("2027-01-10", "2027-01-13"), ("2027-01-08", "2027-01-10"), ("2027-01-13", "2027-01-15"),
            ("2027-01-11", "2027-01-12"), ("2027-01-09", "2027-01-14"), ("2027-01-13", null),
        ];
        foreach ((string startDate, string? endDate) in overlapping)
        {
            HttpResponseMessage refused = await layla.PostAsJsonAsync(TestApi.Url(SchoolWorld.TimeOff(Riyadh)), new { teacherId = mohamed, startDate, endDate });
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("iep.absences.overlap", await refused.CodeAsync());
        }

        Assert.Equal([first], (await ListAsync(layla, SchoolWorld.Absences(Riyadh))).EnumerateArray().Select(Id));

        // The days next to it, another branch and another person are free.
        await SchoolWorld.MarkAbsentAsync(layla, Riyadh, mohamed, "2027-01-08", "2027-01-09");
        await SchoolWorld.MarkAbsentAsync(layla, Riyadh, mohamed, "2027-01-14", "2027-01-15");
        await SchoolWorld.MarkAbsentAsync(layla, Dammam, mohamed, "2027-01-10", "2027-01-13");
        await SchoolWorld.MarkAbsentAsync(layla, Riyadh, w.Noura, "2027-01-10", "2027-01-13");

        await SchoolWorld.SendAsync(layla, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{first}", null, HttpStatusCode.NoContent);
        await SchoolWorld.MarkAbsentAsync(layla, Riyadh, mohamed, "2027-01-10", "2027-01-13");
    }

    [Fact]
    public async Task TwoAbsencesOfOneDay_MarkedAtOnce_GiveOneAbsence()
    {
        using HttpClient huda = await HudaAsync();
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Task<HttpResponseMessage> Mark(string startDate, string endDate) =>
            huda.PostAsJsonAsync(TestApi.Url(SchoolWorld.TimeOff(Riyadh)), new { teacherId = mohamed, startDate, endDate });

        // Several times, as two requests do not meet in the database at the same point each time.
        for (int month = 1; month <= 10; month++)
        {
            HttpResponseMessage[] responses = await Task.WhenAll(
                Mark($"2027-{month:00}-10", $"2027-{month:00}-12"), Mark($"2027-{month:00}-12", $"2027-{month:00}-14"));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            HttpResponseMessage refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("iep.absences.overlap", await refused.CodeAsync());
            Assert.Equal(month, (await ListAsync(huda, SchoolWorld.Absences(Riyadh))).GetArrayLength());
        }
    }

    [Fact]
    public async Task AnAbsenceMarkedWhileAnotherIsBeingSaved_IsRefusedByTheDatabase()
    {
        using HttpClient huda = await HudaAsync();
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);

        HttpResponseMessage refused = await Factory.SendWhileAnotherCommitsAsync(
            """
            insert into iep.teacher_absences ("Id", "BranchId", "TeacherId", "StartDate", "EndDate", "CreatedAt")
            values (gen_random_uuid(), @branch, @teacher, '2027-01-10', '2027-01-12', now())
            """,
            [("branch", Riyadh), ("teacher", mohamed)],
            () => huda.PostAsJsonAsync(TestApi.Url(SchoolWorld.TimeOff(Riyadh)), new { teacherId = mohamed, startDate = "2027-01-12" }));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("iep.absences.overlap", await refused.CodeAsync());
    }

    // ---------------------------------------------------------------- the one action

    [Fact]
    public async Task OneAction_TakesWhoThenWhichDays()
    {
        (HttpClient huda, SchoolWorld w) = await HudaInTheSchoolAsync();
        using HttpClient client = huda;
        string url = SchoolWorld.TimeOff(Riyadh);

        JsonElement branch = await SchoolWorld.SendAsync(huda, HttpMethod.Post, url,
            new { wholeBranch = true, nameAr = "إجازة", nameEn = "Day off", startDate = "2027-01-10", endDate = "2027-01-11" }, HttpStatusCode.Created);
        JsonElement teacher = await SchoolWorld.SendAsync(huda, HttpMethod.Post, url,
            new { teacherId = w.Noura, startDate = "2027-01-12" }, HttpStatusCode.Created);

        Assert.Equal(JsonValueKind.Null, branch.GetProperty("absence").ValueKind);
        Assert.Equal(JsonValueKind.Null, teacher.GetProperty("dayOff").ValueKind);
        Assert.Equal(Id(branch.GetProperty("dayOff")), Id(Assert.Single((await ListAsync(huda, SchoolWorld.DaysOff(Riyadh))).EnumerateArray())));
        Assert.Equal(Id(teacher.GetProperty("absence")), Id(Assert.Single((await ListAsync(huda, SchoolWorld.Absences(Riyadh))).EnumerateArray())));

        // Nobody chosen, or both.
        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { nameAr = "إجازة", nameEn = "Day off", startDate = "2027-02-01" }, "who");
        await RefusedFieldAsync(huda, HttpMethod.Post, url, new { teacherId = w.Noura, wholeBranch = true, nameAr = "إجازة", nameEn = "Day off", startDate = "2027-02-01" }, "who");
    }

    [Theory]
    [InlineData("iep.absences.manage", true)]
    [InlineData("education.branch_calendar.manage", false)]
    public async Task TheOneAction_NeedsOnlyThePermissionOfWhatIsAdded(string removed, bool mayAddDayOff)
    {
        (HttpClient huda, SchoolWorld w) = await HudaInTheSchoolAsync();
        using HttpClient client = huda;
        using HttpClient ahmed = await AhmedAsync();
        string[] codes = await RolePermissionsAsync(ahmed, Supervisor);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/identity/roles/{await Factory.RoleIdAsync(Supervisor)}/permissions",
            new { permissions = codes.Where(c => c != removed) }, HttpStatusCode.OK);

        object dayOff = new { wholeBranch = true, nameAr = "إجازة", nameEn = "Day off", startDate = "2027-01-10" };
        object absence = new { teacherId = w.Noura, startDate = "2027-01-11" };
        await SchoolWorld.SendAsync(huda, HttpMethod.Post, SchoolWorld.TimeOff(Riyadh), mayAddDayOff ? dayOff : absence, HttpStatusCode.Created);
        await SchoolWorld.SendAsync(huda, HttpMethod.Post, SchoolWorld.TimeOff(Riyadh), mayAddDayOff ? absence : dayOff, HttpStatusCode.NotFound);

        // The permission counts in the branch that holds it only.
        await SchoolWorld.SendAsync(huda, HttpMethod.Post, SchoolWorld.TimeOff(Jeddah), mayAddDayOff ? dayOff : absence, HttpStatusCode.NotFound);
    }

    // ---------------------------------------------------------------- who may

    [Fact]
    public async Task ASupervisor_ManagesOnlyTheirBranches_AndTheHeadSupervisorAnyBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        using HttpClient huda = await SignInNewUserAsync("huda", Riyadh);
        using HttpClient layla = await SignInNewUserAsync("layla");
        Guid sara = await Factory.UserIdAsync(ApiFactory.Sara);

        // Sara is a teacher in Jeddah.
        Existing inJeddah = await ExistingAsync(layla, Jeddah, sara);
        await AssertEveryActionIsRefusedAsync(huda, Jeddah, inJeddah);
        huda.WorkIn(null);
        await AssertEveryActionIsRefusedAsync(huda, Jeddah, inJeddah);

        // What was refused changed nothing, and an id of another branch is not found through one's own.
        Assert.Single((await ListAsync(layla, SchoolWorld.Rooms(Jeddah))).EnumerateArray());
        Assert.Single((await ListAsync(layla, SchoolWorld.DaysOff(Jeddah))).EnumerateArray());
        Assert.Single((await ListAsync(layla, SchoolWorld.Absences(Jeddah))).EnumerateArray());
        foreach ((HttpMethod method, string url, object? body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Get, $"{SchoolWorld.Rooms(Riyadh)}/{inJeddah.Room}", null),
            (HttpMethod.Put, $"{SchoolWorld.Rooms(Riyadh)}/{inJeddah.Room}", new { name = "Mine" }),
            (HttpMethod.Post, $"{SchoolWorld.Rooms(Riyadh)}/{inJeddah.Room}/deactivate", null),
            (HttpMethod.Post, $"{SchoolWorld.Rooms(Riyadh)}/{inJeddah.Room}/activate", null),
            (HttpMethod.Put, $"{SchoolWorld.DaysOff(Riyadh)}/{inJeddah.DayOff}", new { nameAr = "لي", nameEn = "Mine", startDate = "2027-05-02" }),
            (HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{inJeddah.DayOff}", null),
            (HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{inJeddah.Absence}", null),
        })
        {
            await SchoolWorld.SendAsync(huda, method, url, body, HttpStatusCode.NotFound);
        }

        // Every action is open to the Head Supervisor in each branch, and to the Supervisor in their own.
        await AssertEveryActionIsAllowedAsync(layla, Jeddah, inJeddah);
        await AssertEveryActionIsAllowedAsync(huda, Riyadh, await ExistingAsync(huda, Riyadh, await Factory.UserIdAsync("noura@demo.masara.local")));
    }

    [Fact]
    public async Task TheCareTeamAGuardianAndTheHigherRoles_AreRefusedEveryAction()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        await CreateUserAsync(ahmed, "coordinator", "academic_coordinator", Riyadh);
        using HttpClient layla = await SignInNewUserAsync("layla");
        Existing existing = await ExistingAsync(layla, Riyadh, w.Noura);

        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        using HttpClient coordinator = await SignInNewUserAsync("coordinator", Riyadh);
        using HttpClient guardian = await GuardianAsync(ahmed);
        using HttpClient sara = await SaraAsync();
        using HttpClient admin = await AdminAsync();

        foreach (HttpClient client in new[] { noura, mohamed, coordinator, guardian, sara, ahmed, admin })
        {
            await AssertEveryActionIsRefusedAsync(client, Riyadh, existing);
        }

        ahmed.WorkIn(Riyadh);
        await AssertEveryActionIsRefusedAsync(ahmed, Riyadh, existing);
        await AssertEveryActionIsAllowedAsync(layla, Riyadh, existing);
    }

    [Fact]
    public async Task OnlyTheTwoSupervisorRoles_CanHoldTheseActions_AndAnAdministratorStillAppointsThem()
    {
        using HttpClient ahmed = await AhmedAsync();
        foreach ((string role, bool holds) in new[]
        {
            (Supervisor, true), (HeadSupervisor, true), ("branch_manager", false), ("company_admin", false), ("platform_admin", false),
        })
        {
            string[] codes = await RolePermissionsAsync(ahmed, role);
            Assert.All(SupervisorOnly, code => Assert.Equal(holds, codes.Contains(code)));
        }

        // An administrator does not hold them, so gives them to no other role, themselves included.
        string branchManager = $"/api/v1/identity/roles/{await Factory.RoleIdAsync("branch_manager")}/permissions";
        string[] wanted = [.. await RolePermissionsAsync(ahmed, "branch_manager"), SupervisorOnly[0]];
        Assert.Equal("identity.delegation.exceeds_scope",
            await (await ahmed.PutAsJsonAsync(TestApi.Url(branchManager), new { permissions = wanted })).CodeAsync());
        Assert.Equal("identity.delegation.exceeds_scope", await (await ahmed.PostAsJsonAsync(TestApi.Url("/api/v1/identity/roles"),
            new { nameAr = "جدولة", nameEn = "Scheduler", level = "branch", permissions = SupervisorOnly })).CodeAsync());

        // Taking one from the Supervisor role can be undone.
        string supervisor = $"/api/v1/identity/roles/{await Factory.RoleIdAsync(Supervisor)}/permissions";
        string[] all = await RolePermissionsAsync(ahmed, Supervisor);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, supervisor, new { permissions = all.Except(SupervisorOnly) }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, supervisor, new { permissions = all }, HttpStatusCode.OK);

        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, mohamed, await Factory.RoleIdAsync(Supervisor), Riyadh)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, mohamed, await Factory.RoleIdAsync(HeadSupervisor), null)).StatusCode);
    }

    // ---------------------------------------------------------------- what other parts of the platform ask

    [Fact]
    public async Task OtherModules_AskWhatADateIsInABranch()
    {
        using HttpClient huda = await HudaAsync();
        DateOnly sunday = new(2027, 1, 10);
        DateOnly friday = new(2027, 1, 15);
        Assert.Equal(new BranchCalendarDay(sunday, true, null, null, null), await DayAsync(Riyadh, sunday));
        Assert.Equal(new BranchCalendarDay(friday, false, null, null, null), await DayAsync(Riyadh, friday));

        await SchoolWorld.SetSchoolDaysAsync(huda, Riyadh, "Friday");
        await SchoolWorld.SetSchoolDayLengthAsync(huda, Riyadh, 330);
        Guid added = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة", "2027-01-14", "2027-01-16");

        Assert.Equal(new BranchCalendarDay(sunday, false, null, null, 330), await DayAsync(Riyadh, sunday));
        BranchCalendarDay dayOff = await DayAsync(Riyadh, friday);
        Assert.NotNull(dayOff.DayOffSince);
        Assert.Equal(new BranchCalendarDay(friday, true, "إجازة", SchoolWorld.DayOffEn, 330) { DayOffId = added, DayOffSince = dayOff.DayOffSince }, dayOff);
        foreach ((int day, bool off) in new[] { (13, false), (14, true), (16, true), (17, false) })
        {
            Assert.Equal(off ? "إجازة" : null, (await DayAsync(Riyadh, new(2027, 1, day))).DayOffNameAr);
        }
        Assert.Equal(new BranchCalendarDay(friday, false, null, null, null), await DayAsync(Jeddah, friday));
    }

    [Fact]
    public async Task OtherModules_AskWhichRoomsAreActive_AndWhetherATeacherIsAbsent()
    {
        (HttpClient huda, SchoolWorld w) = await HudaInTheSchoolAsync();
        using HttpClient client = huda;
        Guid speech = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Speech");
        Guid motor = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Motor");
        await SchoolWorld.DeactivateRoomAsync(huda, Riyadh, speech);
        Guid absence = await SchoolWorld.MarkAbsentAsync(huda, Riyadh, w.Noura, "2027-01-11", "2027-01-12");
        Guid sara = await Factory.UserIdAsync(ApiFactory.Sara);

        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        IBranchResources resources = services.ServiceProvider.GetRequiredService<IBranchResources>();

        Assert.Equal([new RoomSummary(motor, "Motor")], await resources.GetActiveRoomsAsync(Riyadh));
        Assert.Empty(await resources.GetActiveRoomsAsync(Jeddah));
        foreach ((int day, bool absent) in new[] { (10, false), (11, true), (12, true), (13, false) })
        {
            Assert.Equal(absent, await resources.IsTeacherAbsentAsync(Riyadh, w.Noura, new(2027, 1, day)));
        }

        Assert.False(await resources.IsTeacherAbsentAsync(Riyadh, sara, new(2027, 1, 11)));
        Assert.False(await resources.IsTeacherAbsentAsync(Jeddah, w.Noura, new(2027, 1, 11)));

        await SchoolWorld.SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{absence}", null, HttpStatusCode.NoContent);
        Assert.False(await resources.IsTeacherAbsentAsync(Riyadh, w.Noura, new(2027, 1, 11)));
    }

    // ---------------------------------------------------------------- history

    [Fact]
    public async Task EveryChange_IsInTheHistory_WithWhoMadeIt()
    {
        (HttpClient huda, SchoolWorld w) = await HudaInTheSchoolAsync();
        using HttpClient client = huda;
        await SchoolWorld.SetSchoolDaysAsync(huda, Riyadh, "Sunday");
        await SchoolWorld.SetSchoolDayLengthAsync(huda, Riyadh, 300);
        Guid dayOff = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة", "2027-01-10");
        using HttpResponseMessage changed = await ChangeDayOffAsync(huda, dayOff, new { nameAr = "إجازة", nameEn = "Holiday", startDate = "2027-01-11" }, null);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        await SchoolWorld.SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{dayOff}", null, HttpStatusCode.NoContent);
        Guid absence = await SchoolWorld.MarkAbsentAsync(huda, Riyadh, w.Noura, "2027-01-10");
        Guid room = await SchoolWorld.AddRoomAsync(huda, Riyadh, "Speech");
        await SchoolWorld.DeactivateRoomAsync(huda, Riyadh, room);
        await SchoolWorld.ActivateRoomAsync(huda, Riyadh, room);

        using HttpClient ahmed = await AhmedAsync();
        foreach ((string module, string entity, Guid id, string[] actions) in new[]
        {
            ("education", "BranchCalendarSettings", Riyadh, new[] { "Create", "Update" }),
            ("education", "DayOff", dayOff, ["Create", "Delete", "Update"]),
            ("iep", "TeacherAbsence", absence, ["Create"]),
            ("iep", "Room", room, ["Create", "Update", "Update"]),
        })
        {
            JsonElement[] rows = [.. (await ListAsync(ahmed, $"/api/v1/audit?module={module}&entity={entity}&entityId={id}"))
                .GetProperty("items").EnumerateArray()];
            Assert.Equal(actions, rows.Select(r => r.GetProperty("action").GetString()!).Order());
            Assert.All(rows, r => Assert.Equal("huda@masara.test", r.GetProperty("userEmail").GetString()));
        }
    }

    // ---------------------------------------------------------------- helpers

    private sealed record Existing(Guid Room, Guid DayOff, Guid Absence, Guid Teacher);

    private static async Task<Existing> ExistingAsync(HttpClient supervisor, Guid branch, Guid teacher) => new(
        await SchoolWorld.AddRoomAsync(supervisor, branch, "Speech"),
        await SchoolWorld.AddDayOffAsync(supervisor, branch, "إجازة", "2027-05-02"),
        await SchoolWorld.MarkAbsentAsync(supervisor, branch, teacher, "2027-05-03"),
        teacher);

    /// <summary>Every action, valid as it stands; the removals come last.</summary>
    private static (HttpMethod Method, string Url, object? Body)[] Actions(Guid branch, Existing e) =>
    [
        (HttpMethod.Get, SchoolWorld.CalendarSettings(branch), null),
        (HttpMethod.Put, $"{SchoolWorld.CalendarSettings(branch)}/school-days", new { days = SundayToThursday }),
        (HttpMethod.Put, $"{SchoolWorld.CalendarSettings(branch)}/school-day-length", new { minutes = 360 }),
        (HttpMethod.Get, SchoolWorld.DaysOff(branch), null),
        (HttpMethod.Get, SchoolWorld.Rooms(branch), null),
        (HttpMethod.Get, $"{SchoolWorld.Rooms(branch)}/lookup", null),
        (HttpMethod.Get, $"{SchoolWorld.Rooms(branch)}/{e.Room}", null),
        (HttpMethod.Post, SchoolWorld.Rooms(branch), new { name = "Another" }),
        (HttpMethod.Put, $"{SchoolWorld.Rooms(branch)}/{e.Room}", new { name = "Renamed" }),
        (HttpMethod.Post, $"{SchoolWorld.Rooms(branch)}/{e.Room}/deactivate", null),
        (HttpMethod.Post, $"{SchoolWorld.Rooms(branch)}/{e.Room}/activate", null),
        (HttpMethod.Get, SchoolWorld.Absences(branch), null),
        (HttpMethod.Get, $"{SchoolWorld.Absences(branch)}/teachers", null),
        (HttpMethod.Post, SchoolWorld.TimeOff(branch), new { wholeBranch = true, nameAr = "يوم", nameEn = "Day off", startDate = "2027-06-01" }),
        (HttpMethod.Post, SchoolWorld.TimeOff(branch), new { teacherId = e.Teacher, startDate = "2027-06-02" }),
        (HttpMethod.Put, $"{SchoolWorld.DaysOff(branch)}/{e.DayOff}", new { nameAr = "يوم", nameEn = "Day off", startDate = "2027-05-02" }),
        (HttpMethod.Delete, $"{SchoolWorld.DaysOff(branch)}/{e.DayOff}", null),
        (HttpMethod.Delete, $"{SchoolWorld.Absences(branch)}/{e.Absence}", null),
    ];

    private static async Task AssertEveryActionIsRefusedAsync(HttpClient client, Guid branch, Existing existing)
    {
        foreach ((HttpMethod method, string url, object? body) in Actions(branch, existing))
        {
            HttpStatusCode status = await StatusAsync(client, method, url, body);
            Assert.True(status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, $"{method} {url}: {(int)status}");
        }
    }

    private static async Task AssertEveryActionIsAllowedAsync(HttpClient client, Guid branch, Existing existing)
    {
        foreach ((HttpMethod method, string url, object? body) in Actions(branch, existing))
        {
            HttpStatusCode status = await StatusAsync(client, method, url, body);
            Assert.True((int)status is >= 200 and < 300, $"{method} {url}: {(int)status}");
        }
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, HttpMethod method, string url, object? body)
    {
        using HttpRequestMessage request = new(method, TestApi.Url(url)) { Content = body is null ? null : JsonContent.Create(body) };
        return (await client.SendAsync(request)).StatusCode;
    }

    /// <summary>The request is refused as invalid, naming <paramref name="field"/> and nothing else.</summary>
    private static async Task RefusedFieldAsync(HttpClient client, HttpMethod method, string url, object body, string field)
    {
        JsonElement problem = await SchoolWorld.SendAsync(client, method, url, body, HttpStatusCode.BadRequest);
        Assert.Equal([field], problem.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()));
    }

    /// <summary>The name belongs to a deactivated Room, and the answer names that Room so it can be activated instead.</summary>
    private static async Task RefusedForDeactivatedRoomAsync(HttpResponseMessage response, Guid room, string name)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        JsonElement problem = await response.ReadAsync<JsonElement>();
        Assert.Equal("iep.rooms.name_taken_inactive", problem.GetProperty("code").GetString());
        Assert.Equal(room, problem.GetProperty("roomId").GetGuid());
        Assert.Equal(name, problem.GetProperty("roomName").GetString());
    }

    /// <summary>Huda, signed in as a Supervisor of Riyadh.</summary>
    private async Task<HttpClient> HudaAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        return await SignInNewUserAsync("huda", Riyadh);
    }

    private async Task<(HttpClient Huda, SchoolWorld World)> HudaInTheSchoolAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld world = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        return (await HudaAsync(), world);
    }

    /// <summary>The guardian of a student of Riyadh, signed in.</summary>
    private async Task<HttpClient> GuardianAsync(HttpClient ahmed)
    {
        const string idNumber = "1700000081";
        await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), idNumber);
        string token = await Factory.Emails.WaitForTokenAsync($"g{idNumber}@parents.test");
        HttpClient guardian = Factory.CreateClient();
        await SchoolWorld.SendAsync(guardian, HttpMethod.Post, "/api/v1/identity/auth/reset-password",
            new { token, newPassword = NewPassword }, HttpStatusCode.NoContent);
        JsonElement login = await SchoolWorld.SendAsync(guardian, HttpMethod.Post, "/api/v1/identity/auth/login/phone",
            new { phone = "0580000081", password = NewPassword }, HttpStatusCode.OK);
        guardian.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        return guardian;
    }

    private async Task<string[]> RolePermissionsAsync(HttpClient client, string key) =>
        [.. (await ListAsync(client, $"/api/v1/identity/roles/{await Factory.RoleIdAsync(key)}"))
            .GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!)];

    private static Task<JsonElement> ListAsync(HttpClient client, string url) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    private static Task<JsonElement> SettingsAsync(HttpClient client, Guid branch) => ListAsync(client, SchoolWorld.CalendarSettings(branch));

    private static string[] SchoolDays(JsonElement settings) =>
        [.. settings.GetProperty("schoolDays").EnumerateArray().Select(d => d.GetString()!)];

    private async Task<BranchCalendarDay> DayAsync(Guid branch, DateOnly date)
    {
        await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
        return await services.ServiceProvider.GetRequiredService<IBranchCalendar>().GetDayAsync(branch, date);
    }

    /// <summary>The requests get the days off of the branch in this order, each while the one before it is still being saved.</summary>
    private Task<HttpResponseMessage[]> SendInTurnAsync(params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("education.days_off", Riyadh))], requests);

    private Task<HttpResponseMessage> ChangeDayOffAsync(HttpClient client, Guid id, object body, uint? version)
    {
        HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{SchoolWorld.DaysOff(Riyadh)}/{id}")) { Content = JsonContent.Create(body) };
        if (version is { } read)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{read}\"");
        }

        return client.SendAsync(request);
    }

    private static uint Version(JsonElement item) => item.GetProperty("version").GetUInt32();

    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();
}
