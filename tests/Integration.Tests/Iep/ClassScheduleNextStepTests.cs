using System.Net;
using System.Text.Json;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 94: the one next step that a week shows.</summary>
public sealed class ClassScheduleNextStepTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task TheWeek_AndEachChangeOfIt_SayTheNextStep()
    {
        using Planned p = await PlannedAsync();

        // No week before this one has anything.
        Assert.Equal("Fill", NextStepOf(await ScheduleAsync(p.Huda)));
        Assert.Equal("Fill", NextStepOf(await ScheduleAsync(p.Huda, NextSunday)));

        Assert.Equal("ChooseDays", NextStepOf(await PlaceAsync(p.Huda, p.Service, Wednesday)));
        Assert.Equal("CopyPreviousWeek", NextStepOf(await ScheduleAsync(p.Huda, NextSunday)));
        JsonElement second = await PlaceAsync(p.Huda, p.Service, Thursday);
        Assert.Equal("Approve", NextStepOf(second));

        Assert.Null(NextStepOf(await ApproveWeekAsync(p.Huda)));

        // An approved week that misses a session again asks for its day, and not for another approval.
        Assert.Equal("ChooseDays", NextStepOf(await ReadAsync(TryTakeOutAsync(p.Huda, ItemOfEdit(second)))));
        Assert.Null(NextStepOf(await PlaceAsync(p.Huda, p.Service, Thursday)));
    }

    [Fact]
    public async Task ADayFromTheIep_MakesAWeekNotEmpty_AndAWeekThatIsOverHasNoStep()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlanAsync(p.Huda, p.Iep, p.Speech, (3, NextMonday));

        Assert.Equal("ChooseDays", NextStepOf(await ScheduleAsync(p.Huda, NextSunday)));
        Assert.Null(NextStepOf(await ScheduleAsync(p.Huda, "2030-01-08")));
    }

    [Fact]
    public async Task WhatHasNoSessionLeftForTheWeek_IsNothingToCopy()
    {
        using Planned p = await PlannedAsync();
        foreach (string day in new[] { Wednesday, Thursday, Wednesday, Thursday })
        {
            await PlaceAsync(p.Huda, p.Service, day);
        }

        Assert.Equal("Approve", NextStepOf(await ScheduleAsync(p.Huda, NextSunday)));
    }
}
