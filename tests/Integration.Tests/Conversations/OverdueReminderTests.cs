using System.Net;
using System.Text.Json;
using Education.Contracts;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Conversations;

/// <summary>The one reminder each Supervisor of the branch gets when a conversation becomes overdue. It goes to the main
/// channel, which is email here because staff have no phone unless they add one, with a link and none of the text.</summary>
public sealed class OverdueReminderTests(ApiFactory factory) : LiveTestBase(factory)
{
    private const string Overdue = "conversations.overdue";

    [Fact]
    public Task EachSupervisorOfTheBranch_IsRemindedOnce_OnTheMainChannel_WithTheLinkOnly() => WithEmailAsync(async w =>
    {
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, "عنوان سري", "نص سري"));

        w.MoveTo(DayOfWeek.Tuesday, 9);
        await RunAsync();
        Assert.Empty(MainChannel(id));

        w.MoveTo(DayOfWeek.Tuesday, 11);
        await RunAsync();
        string[] sent = MainChannel(id);
        Assert.Equal(3, sent.Length);
        Assert.Single(sent, l => l.Contains("Email to h***@masara.test ", StringComparison.Ordinal));
        Assert.Single(sent, l => l.Contains("Email to o***@masara.test ", StringComparison.Ordinal));
        Assert.Single(sent, l => l.Contains("Email to h***@demo.masara.local ", StringComparison.Ordinal));
        Assert.All(sent, l =>
        {
            Assert.Matches($"https?://[^ ]+/conversations/{id}", l);
            Assert.DoesNotContain("سري", l, StringComparison.Ordinal);
        });

        // Not when the job runs again, nor on another day.
        await RunAsync();
        Assert.Equal(3, MainChannel(id).Length);
        w.MoveTo(DayOfWeek.Monday, 11);
        await RunAsync();
        Assert.Empty(MainChannel(id));

        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.OmarAsync(), await w.HessaAsync() })
        {
            JsonElement reminder = Assert.Single(await ToldAsync(supervisor, Overdue));
            Assert.Equal($"/conversations/{id}", Text(reminder, "link"));
            Assert.Contains("مهلة الرد", Text(reminder, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain("نص سري", reminder.GetRawText(), StringComparison.Ordinal);
        }

        foreach (HttpClient other in new[] { await w.KhaledAsync(), await w.HindAsync(), await w.ReemAsync(), await w.LaylaAsync(), await w.SaraAsync(), await w.AhmedAsync() })
        {
            Assert.Empty(await ToldAsync(other, Overdue));
        }
    });

    [Fact]
    public Task WhatComesDueAtNight_IsMarkedAtOnce_AndRemindedOnceInTheMorning() => WithEmailAsync(async w =>
    {
        w.MoveTo(DayOfWeek.Sunday, 22);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        foreach ((DayOfWeek day, int hour) in new[] { (DayOfWeek.Tuesday, 23), (DayOfWeek.Wednesday, 7) })
        {
            w.MoveTo(day, hour);
            await RunAsync();
            await NobodyIsRemindedAsync(w, id);
            foreach (HttpClient reader in new[] { await w.HudaAsync(), await w.LaylaAsync(), await w.AhmedAsync() })
            {
                Assert.True(Assert.Single(await BranchInboxAsync(reader, Riyadh)).GetProperty("isOverdue").GetBoolean());
            }
        }

        w.MoveTo(DayOfWeek.Wednesday, 8);
        await RunAsync();
        await RunAsync();
        await EachIsRemindedOnceAsync(w, id);
    });

    [Fact]
    public Task WhatComesDueInTheEvening_IsNotRemindedFrom20() => WithEmailAsync(async w =>
    {
        w.MoveTo(DayOfWeek.Sunday, 19);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        w.MoveTo(DayOfWeek.Tuesday, 20);
        await RunAsync();
        await NobodyIsRemindedAsync(w, id);

        w.MoveTo(DayOfWeek.Wednesday, 8);
        await RunAsync();
        await EachIsRemindedOnceAsync(w, id);
    });

    [Fact]
    public Task WhatComesDueBeforeAWeekendAndADayOff_WaitsForTheNextWorkingDay() => WithEmailAsync(async w =>
    {
        // The Sunday after the weekend is the day off.
        w.MoveTo(DayOfWeek.Tuesday, 21);
        await SchoolWorld.AddDayOffAsync(await w.LaylaAsync(), Riyadh, "إجازة", InDays(5));
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        foreach ((DayOfWeek day, int hour) in new[]
        {
            (DayOfWeek.Thursday, 22), (DayOfWeek.Friday, 11), (DayOfWeek.Saturday, 11), (DayOfWeek.Sunday, 11), (DayOfWeek.Monday, 7),
        })
        {
            w.MoveTo(day, hour);
            await RunAsync();
            await NobodyIsRemindedAsync(w, id);
        }

        w.MoveTo(DayOfWeek.Monday, 8);
        await RunAsync();
        await EachIsRemindedOnceAsync(w, id);
    });

    [Fact]
    public Task WhatIsAnsweredOrClosedBeforeTheMorning_IsNotReminded() => WithEmailAsync(async w =>
    {
        w.MoveTo(DayOfWeek.Sunday, 22);
        Guid answered = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid closed = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        w.MoveTo(DayOfWeek.Tuesday, 23);
        await RunAsync();
        await WriteAsync(await w.HudaAsync(), answered, "رد");
        await CloseAsync(await w.HudaAsync(), closed);

        // The guardians are told of the answer now, so that nothing of it is left for the morning.
        await Factory.ProcessOutboxAsync();

        w.MoveTo(DayOfWeek.Wednesday, 9);
        await RunAsync();
        await NobodyIsRemindedAsync(w, answered);
        await NobodyIsRemindedAsync(w, closed);
    });

    [Fact]
    public Task TheHours_AreOnTheClockOfTheBranch() => WithEmailAsync(async w =>
    {
        // Six hours ahead of Riyadh, whose clock the test moves.
        Assert.Equal(HttpStatusCode.OK, (await SetAsync(await w.AhmedAsync(), $"localization.timeZone/branches/{Riyadh}", "Asia/Tokyo")).StatusCode);
        w.MoveTo(DayOfWeek.Sunday, 9);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        // 21:00 in the branch, and then 07:00 and 08:00 of the next day.
        foreach ((DayOfWeek day, int hour) in new[] { (DayOfWeek.Tuesday, 15), (DayOfWeek.Wednesday, 1) })
        {
            w.MoveTo(day, hour);
            await RunAsync();
            await NobodyIsRemindedAsync(w, id);
        }

        w.MoveTo(DayOfWeek.Wednesday, 2);
        await RunAsync();
        await EachIsRemindedOnceAsync(w, id);
    });

    [Fact]
    public Task WhileTheResponseTimeIsEmpty_NobodyIsReminded() => WithEmailAsync(async w =>
    {
        await SetResponseTimeAsync(await w.LaylaAsync(), null);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        w.MoveOn(TimeSpan.FromDays(60));
        w.MoveTo(DayOfWeek.Wednesday, 11);
        await RunAsync();

        Assert.Empty(MainChannel(id));
        Assert.Empty(await ToldAsync(await w.HudaAsync(), Overdue));
    });

    [Fact]
    public Task AnAnswerBeforeTheReminderGoesOut_StopsIt_AndTheNextQuestionHasItsOwn() => WithEmailAsync(async w =>
    {
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        w.MoveTo(DayOfWeek.Wednesday, 11);
        await RunInboxJobAsync();
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(await w.OmarAsync(), Overdue));

        for (int reminders = 1; reminders <= 2; reminders++)
        {
            await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");

            // A week later.
            w.MoveTo(DayOfWeek.Wednesday, 11);
            await RunAsync();
            Assert.Equal(reminders, (await ToldAsync(await w.OmarAsync(), Overdue)).Length);
            await CloseAsync(await w.HudaAsync(), id);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnAnswerOrClosing_HandlesTheReminderForTheOtherSupervisors(bool closes) => WithEmailAsync(async w =>
    {
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        w.MoveTo(DayOfWeek.Wednesday, 11);
        await RunAsync();
        Assert.Equal([false], await HandledAsync(await w.OmarAsync(), id, Overdue));
        Assert.Equal(2, await UnreadAsync(await w.OmarAsync()));

        if (closes)
        {
            await CloseAsync(await w.HudaAsync(), id);
        }
        else
        {
            await WriteAsync(await w.HudaAsync(), id, "رد");
        }

        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await HandledAsync(await w.OmarAsync(), id, Overdue));
        Assert.Equal(0, await UnreadAsync(await w.OmarAsync()));
    });

    [Fact]
    public Task TheReminder_IsRead_WhenSomeoneWhoReadTheMessageBefore_OpensTheConversationAgain() => WithEmailAsync(async w =>
    {
        // Huda is a guardian of the student too, so how far she reads is recorded.
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });
        w.MoveTo(DayOfWeek.Sunday, 10);
        JsonElement opened = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(opened);
        Guid question = Id(Messages(opened)[0]);
        await ReadUpToAsync(await w.HudaAsync(), id, question);
        w.MoveTo(DayOfWeek.Wednesday, 11);
        await RunAsync();
        Assert.Equal([false], await ReadAsync(await w.HudaAsync(), id, Overdue));

        await ReadUpToAsync(await w.HudaAsync(), id, question);
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await ReadAsync(await w.HudaAsync(), id, Overdue));
        Assert.Equal([false], await ReadAsync(await w.OmarAsync(), id, Overdue));
        Assert.Equal([false], await HandledAsync(await w.HudaAsync(), id, Overdue));
    });

    [Fact]
    public Task WhileTheBranchIsDeactivated_NobodyIsRemindedOfWhatTheyCannotOpen() => WithEmailAsync(async w =>
    {
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        string branch = $"/api/v1/organization/branches/{Riyadh}";
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"{branch}/deactivate", null, HttpStatusCode.OK);
        w.MoveTo(DayOfWeek.Wednesday, 11);
        await RunAsync();
        Assert.Empty(MainChannel(id));

        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"{branch}/activate", null, HttpStatusCode.OK);
        await RunAsync();
        Assert.Equal(3, MainChannel(id).Length);
    });

    [Fact]
    public Task BecomingOverdue_IsToldLive_ToTheSupervisorsAndTheOrganizationAdministrator_NotToAGuardian() => WithEmailAsync(async w =>
    {
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        w.MoveTo(DayOfWeek.Wednesday, 11);
        LiveClient[] told = [await ConnectAsync(await w.HudaAsync()), await ConnectAsync(await w.LaylaAsync()), await ConnectAsync(await w.AhmedAsync())];
        LiveClient guardian = await ConnectAsync(await w.HindAsync());

        await RunInboxJobAsync();
        await RunInboxJobAsync();
        await WriteAsync(await w.OmarAsync(), id, "رد");

        foreach (LiveClient live in told)
        {
            LiveItem overdue = await live.SkipToAsync("conversationOverdue");
            Assert.Equal(["conversationId"], Properties(overdue.Data));
            Assert.Equal(id, overdue.Guid("conversationId"));
            await live.NextAsync("messagePosted");
        }

        // The first they hear is the answer.
        await guardian.NextAsync("messagePosted");
    });

    [Fact]
    public async Task WithTheMainChannelOfTheStart_ItGoesBySms_ToASupervisorWhoHasAPhone()
    {
        using ConversationWorld w = await WorldAsync();
        await SchoolWorld.SendAsync(await w.HudaAsync(), HttpMethod.Put, "/api/v1/identity/me", new { fullName = "huda", phoneNumber = "0505550607" }, HttpStatusCode.OK);
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        w.MoveTo(DayOfWeek.Wednesday, 11);
        await RunAsync();

        string sent = Assert.Single(MainChannel(id));
        Assert.Contains("Sms to +9665******07 ", sent, StringComparison.Ordinal);
        Assert.Matches($"https?://[^ ]+/conversations/{id}", sent);

        // Omar has no phone: he is told in the app only.
        Assert.Single(await ToldAsync(await w.HudaAsync(), Overdue));
        Assert.Single(await ToldAsync(await w.OmarAsync(), Overdue));
    }

    [Fact]
    public async Task ABranchWhoseCalendarCannotBeRead_DoesNotKeepAnotherFromBeingReminded()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        HttpClient khaled = await w.KhaledAsync();
        await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync());
        await OpenQuestionAsync(khaled, w.Student);
        w.MoveTo(DayOfWeek.Wednesday, 11);

        using (WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            ServiceDescriptor real = services.Last(d => d.ServiceType == typeof(IBranchCalendar));
            services.AddScoped<IBranchCalendar>(sp => new CalendarFailingFor(
                Jeddah, (IBranchCalendar)ActivatorUtilities.CreateInstance(sp, real.ImplementationType!)));
        })))
        {
            await RunInboxJobAsync(host.Services);
        }

        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(await w.HudaAsync(), Overdue));
        Assert.Empty(await ToldAsync(await w.ReemAsync(), Overdue));

        // It is tried again on the next run.
        await RunAsync();
        Assert.Single(await ToldAsync(await w.HudaAsync(), Overdue));
        Assert.Single(await ToldAsync(await w.ReemAsync(), Overdue));
    }

    [Fact]
    public async Task AResponseTimeLongerThanThereAreDates_RemindsNobody()
    {
        using ConversationWorld w = await WorldAsync();
        await SetResponseTimeAsync(await w.HudaAsync(), int.MaxValue);
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);

        w.MoveOn(TimeSpan.FromDays(60));
        w.MoveTo(DayOfWeek.Wednesday, 11);
        await RunAsync();

        Assert.Empty(await ToldAsync(await w.HudaAsync(), Overdue));
    }

    /// <summary>Runs the test with email as the main channel, and puts that back: the host keeps settings in memory.</summary>
    private async Task WithEmailAsync(Func<ConversationWorld, Task> test)
    {
        using ConversationWorld w = await WorldAsync();
        await SetMainChannelAsync("Email");
        try
        {
            await test(w);
        }
        finally
        {
            await SetMainChannelAsync("Sms");
        }

        async Task SetMainChannelAsync(string value) =>
            await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Put, "/api/v1/configuration/settings/notifications.primaryChannel/global",
                new { value }, HttpStatusCode.OK);
    }

    private async Task RunAsync()
    {
        await RunInboxJobAsync();
        await Factory.ProcessOutboxAsync();
    }

    /// <summary>Neither in the app, ever, nor on the main channel since the clock was last moved.</summary>
    private async Task NobodyIsRemindedAsync(ConversationWorld w, Guid conversation)
    {
        Assert.Empty(MainChannel(conversation));
        foreach (HttpClient person in new[] { await w.HudaAsync(), await w.OmarAsync(), await w.HessaAsync(), await w.AhmedAsync() })
        {
            Assert.Empty(await ToldAsync(person, Overdue));
        }
    }

    /// <summary>The three Supervisors of the branch, in the app and by email, and not the Organization Administrator.</summary>
    private async Task EachIsRemindedOnceAsync(ConversationWorld w, Guid conversation)
    {
        Assert.Equal(3, MainChannel(conversation).Length);
        Assert.Single(await ToldAsync(await w.HudaAsync(), Overdue));
        Assert.Single(await ToldAsync(await w.OmarAsync(), Overdue));
        Assert.Single(await ToldAsync(await w.HessaAsync(), Overdue));
        Assert.Empty(await ToldAsync(await w.AhmedAsync(), Overdue));
    }

    /// <summary>What went out about the conversation since the clock was last moved. A guardian's message goes to the
    /// Supervisors in the app only, so it is not among them.</summary>
    private string[] MainChannel(Guid conversation) =>
        [.. Factory.Console.Lines.Where(l => l.Contains(conversation.ToString(), StringComparison.Ordinal)
            && l.Contains("[notifications:console]", StringComparison.Ordinal))];

    /// <summary>The real calendar, except for one branch.</summary>
    private sealed class CalendarFailingFor(Guid failing, IBranchCalendar real) : IBranchCalendar
    {
        public Task<BranchCalendarDay> GetDayAsync(Guid branchId, DateOnly date, CancellationToken ct = default) => real.GetDayAsync(branchId, date, ct);

        public Task<IReadOnlyList<BranchCalendarDay>> GetDaysAsync(Guid branchId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
            branchId == failing ? throw new InvalidOperationException("The calendar cannot be read.") : real.GetDaysAsync(branchId, from, to, ct);
    }
}
