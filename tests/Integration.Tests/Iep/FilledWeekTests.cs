using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 94: a week with nothing to copy, filled with suggested days.</summary>
public sealed class FilledWeekTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task ASupervisorFillsAWeek_AsADraft_ThatChangesNoSessionAndTellsNobody()
    {
        using Planned p = await PlannedAsync();
        await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await DrainOutboxAsync();
        string sessions = string.Concat((await SessionsOfAsync(p.Huda, p.Iep, p.Speech)).Select(s => s.GetRawText()));
        int lines = (await HistoryAsync(p.Huda, p.Iep)).Length;
        string told = (await GetAsync(p.Mohamed, "/api/v1/notifications/me")).GetRawText();

        JsonElement filled = await ReadAsync(TryFillAsync(p.Huda, NextSunday));

        // Four sessions of Mohamed, each on the lightest day after those before it.
        Assert.Equal((4, 0), PlacedIn(filled));
        JsonElement week = filled.GetProperty("week");
        Assert.Equal(("Draft", "Approve"), (StateOfWeek(week), NextStepOf(week)));
        Assert.Equal([1, 1, 1, 1, 0], WeekFrom(NextSunday).Select(d => DayOf(week, p.MohamedId, d).Sessions));
        Assert.All(ItemsOfWeek(week), i => Assert.Equal(
            (true, true, "Normal", true), (Is(i, "isDraft"), IsNull(i, "room"), Text(i, "priority"), IsNull(i, "groupId"))));
        Assert.Equal(LineOf(week), LineOf(await ScheduleAsync(p.Layla, NextSunday)));

        await DrainOutboxAsync();
        Assert.Equal(sessions, string.Concat((await SessionsOfAsync(p.Huda, p.Iep, p.Speech)).Select(s => s.GetRawText())));
        Assert.Equal(lines, (await HistoryAsync(p.Huda, p.Iep)).Length);
        Assert.Equal(told, (await GetAsync(p.Mohamed, "/api/v1/notifications/me")).GetRawText());
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%ClassSchedule%'"));
    }

    [Fact]
    public async Task WhatHasNoDayThatFits_StaysToPlace_AndTheWeekIsADraftAllTheSame()
    {
        using Planned p = await PlannedAsync();
        await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await SetLengthAsync(p.Huda, 45);

        // Three days are left of this week, and Mohamed has one session on each of them.
        JsonElement filled = await ReadAsync(TryFillAsync(p.Huda, Wednesday));
        Assert.Equal((3, 1), PlacedIn(filled));
        Assert.Equal("ChooseDays", NextStepOf(filled.GetProperty("week")));
        Assert.Single(await ToPlaceAsync(p.Huda));

        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", "2030-01-27", "2030-01-31");
        filled = await ReadAsync(TryFillAsync(p.Huda, "2030-01-27"));
        Assert.Equal(0, PlacedIn(filled).Placed);
        Assert.Equal(("Draft", "ChooseDays", string.Empty),
            (StateOfWeek(filled.GetProperty("week")), NextStepOf(filled.GetProperty("week")), LineOf(filled.GetProperty("week"))));
    }

    [Fact]
    public async Task OnlyAnEmptyWeekWithNothingToCopy_IsFilled()
    {
        using Planned p = await PlannedAsync();
        await AssertRefusedAsync(HttpStatusCode.Conflict, WeekOver, TryFillAsync(p.Huda, "2030-01-08"));
        await AssertInvalidAsync(TryFillAsync(p.Huda, null), "week");
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        await AssertRefusedAsync(HttpStatusCode.Conflict, NotEmpty, TryFillAsync(p.Huda, Wednesday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.class_schedule.can_copy", TryFillAsync(p.Huda, NextSunday));

        // An approved week is changed session by session, also when nothing stands in it.
        await ReadAsync(TryApproveWeekAsync(p.Huda, NextSunday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotEmpty, TryFillAsync(p.Huda, NextSunday));
        Assert.Equal($"1@{Wednesday}*", LineOf(await ScheduleAsync(p.Huda)));
    }

    private static string[] WeekFrom(string sunday) =>
        [.. Enumerable.Range(0, 5).Select(d => DateOnly.Parse(sunday, null).AddDays(d).ToString("yyyy-MM-dd", null))];
}
