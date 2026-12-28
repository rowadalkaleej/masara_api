using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 94: the sessions that are still to place, one at a time, each with one suggested day.</summary>
public sealed class SessionsToPlaceTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task ASupervisor_SeesEachSessionThatIsLeft_WithASuggestion_AndTakesItOrAnotherDay()
    {
        using Planned p = await PlannedAsync();
        await SetLengthAsync(p.Huda, 60);

        // Two of the four, as the register says. The second one goes by the first one on its suggested day.
        Assert.Equal("SPEECH:2", LeftOf(StudentIn(await ScheduleAsync(p.Huda), p.World.Student)));
        JsonElement[] toPlace = await ToPlaceAsync(p.Huda);
        Assert.Equal([(p.Service, Today), (p.Service, Wednesday)], toPlace.Select(SuggestionOf));
        Assert.Equal([DayPast, DayPast, null, null, null], CodesOf(toPlace[0]));
        Assert.Equal([DayPast, DayPast, TeacherFull, null, null], CodesOf(toPlace[1]));
        Assert.Equal([LastSunday, Yesterday, Today, Wednesday, Thursday], toPlace[1].GetProperty("days").EnumerateArray().Select(d => Text(d, "date")));

        // Reading it placed nothing, so a session that is left without a day is still counted.
        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal(("None", string.Empty, "SPEECH:2"), (StateOfWeek(week), LineOf(week), LeftOf(StudentIn(week, p.World.Student))));

        await PlaceAsync(p.Huda, p.Service, Today);
        Assert.Equal([(p.Service, Wednesday)], (await ToPlaceAsync(p.Huda)).Select(SuggestionOf));

        // Another day than the suggested one goes through the same checks.
        await AssertRefusedAsync(TeacherFull, TryPlaceAsync(p.Huda, p.Service, Today));
        await PlaceAsync(p.Huda, p.Service, Thursday);
        Assert.Empty(await ToPlaceAsync(p.Huda));
        Assert.Equal($"1@{Today}* 2@{Thursday}*", LineOf(await ScheduleAsync(p.Huda)));
    }

    [Fact]
    public async Task TheSuggestion_IsTheLightestDayOfTheTeacher_AndNoDayWithTheServiceAlready()
    {
        using Planned p = await PlannedAsync();
        (_, _, Guid other) = await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await PlaceAsync(p.Huda, other, Today);
        await PlaceAsync(p.Huda, other, Today);
        await PlaceAsync(p.Huda, other, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Thursday);

        // Wednesday and Thursday have one session each, and Salem has his on Thursday.
        Assert.Equal([(p.Service, Wednesday)], (await ToPlaceAsync(p.Huda)).Select(SuggestionOf));

        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        Assert.Equal([(p.Service, Today)], (await ToPlaceAsync(p.Huda)).Select(SuggestionOf));
    }

    [Fact]
    public async Task WhenNoDayFits_TheSessionIsThereWithoutASuggestion_AndEachDaySaysWhy()
    {
        using Planned p = await PlannedAsync();
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Today, Wednesday);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Thursday);

        JsonElement[] toPlace = await ToPlaceAsync(p.Huda);

        Assert.Equal([(p.Service, null), (p.Service, null)], toPlace.Select(SuggestionOf));
        Assert.All(toPlace, s => Assert.Equal([DayPast, DayPast, TeacherAbsent, TeacherAbsent, "iep.sessions.day_off"], CodesOf(s)));
        Assert.Equal("إجازة", Text(toPlace[0].GetProperty("days")[4].GetProperty("refusal"), "dayOffName"));
        await AssertRefusedAsync(TeacherAbsent, TryPlaceAsync(p.Huda, p.Service, Wednesday));
    }

    /// <summary>On the real date, because the school year of the tests is about that.</summary>
    [Fact]
    public async Task TheyComeByGradeAndStudent_AsInTheRegister()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        JsonElement iep = await ActiveAsync(w, InDays(30));
        (_, _, Guid withoutClass) = await CopyForAnotherStudentAsync(w, iep, "1800000002");
        (Guid second, _, Guid inSecondGrade) = await CopyForAnotherStudentAsync(w, iep, "1800000003");
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{second}/enrolments",
            new { academicYearId = c.School.Year, gradeId = c.School.G2, groupId = c.School.Group2A }, HttpStatusCode.Created);
        Guid salems = Id(Assert.Single(SessionServices(iep)));

        // A whole week that is still to come.
        Assert.Equal([salems, salems, inSecondGrade, inSecondGrade, withoutClass, withoutClass], await ServicesAsync());

        await Factory.ExecuteAsync("update education.grades set \"Sequence\" = 90 where \"Id\" = @g1", ("g1", c.School.G1));
        Assert.Equal([inSecondGrade, inSecondGrade, salems, salems, withoutClass, withoutClass], await ServicesAsync());

        async Task<IEnumerable<Guid>> ServicesAsync() => (await ToPlaceAsync(w.Huda, InDays(7))).Select(s => SuggestionOf(s).Service);
    }

    private static (Guid Service, string? Day) SuggestionOf(JsonElement toPlace) =>
        (toPlace.GetProperty("sessionServiceId").GetGuid(), Text(toPlace, "suggestedDay"));

    private static IEnumerable<string?> CodesOf(JsonElement toPlace) =>
        toPlace.GetProperty("days").EnumerateArray().Select(d => IsNull(d, "refusal") ? null : Text(d.GetProperty("refusal"), "code"));
}
