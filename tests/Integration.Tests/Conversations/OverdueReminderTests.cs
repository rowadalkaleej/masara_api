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
        Assert.Equal(2, sent.Length);
        Assert.Single(sent, l => l.Contains("Email to h***@masara.test ", StringComparison.Ordinal));
        Assert.Single(sent, l => l.Contains("Email to o***@masara.test ", StringComparison.Ordinal));
        Assert.All(sent, l =>
        {
            Assert.Matches($"https?://[^ ]+/conversations/{id}", l);
            Assert.DoesNotContain("سري", l, StringComparison.Ordinal);
        });

        // Not when the job runs again, nor on another day.
        await RunAsync();
        Assert.Equal(2, MainChannel(id).Length);
        w.MoveTo(DayOfWeek.Monday, 11);
        await RunAsync();
        Assert.Empty(MainChannel(id));

        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.OmarAsync() })
        {
            JsonElement reminder = Assert.Single(await ToldAsync(supervisor, Overdue));
            Assert.Equal($"/conversations/{id}", Text(reminder, "link"));
            Assert.DoesNotContain("نص سري", reminder.GetRawText(), StringComparison.Ordinal);
        }

        foreach (HttpClient other in new[] { await w.KhaledAsync(), await w.HindAsync(), await w.ReemAsync(), await w.LaylaAsync(), await w.SaraAsync() })
        {
            Assert.Empty(await ToldAsync(other, Overdue));
        }
    });

    [Fact]
    public Task WhileTheResponseTimeIsEmpty_NobodyIsReminded() => WithEmailAsync(async w =>
    {
        await SetResponseTimeAsync(await w.LaylaAsync(), null);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        w.MoveOn(TimeSpan.FromDays(60));
        await RunAsync();

        Assert.Empty(MainChannel(id));
        Assert.Empty(await ToldAsync(await w.HudaAsync(), Overdue));
    });

    [Fact]
    public Task AnAnswerBeforeTheReminderGoesOut_StopsIt_AndTheNextQuestionHasItsOwn() => WithEmailAsync(async w =>
    {
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        w.MoveOn(TimeSpan.FromDays(7));
        await RunInboxJobAsync();
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(await w.OmarAsync(), Overdue));

        for (int reminders = 1; reminders <= 2; reminders++)
        {
            await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
            w.MoveOn(TimeSpan.FromDays(7));
            await RunAsync();
            Assert.Equal(reminders, (await ToldAsync(await w.OmarAsync(), Overdue)).Length);
            await CloseAsync(await w.HudaAsync(), id);
        }
    });

    [Fact]
    public Task WhileTheBranchIsDeactivated_NobodyIsRemindedOfWhatTheyCannotOpen() => WithEmailAsync(async w =>
    {
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        string branch = $"/api/v1/organization/branches/{Riyadh}";
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"{branch}/deactivate", null, HttpStatusCode.OK);
        w.MoveOn(TimeSpan.FromDays(7));
        await RunAsync();
        Assert.Empty(MainChannel(id));

        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"{branch}/activate", null, HttpStatusCode.OK);
        await RunAsync();
        Assert.Equal(2, MainChannel(id).Length);
    });

    [Fact]
    public Task BecomingOverdue_IsToldLive_ToTheSupervisorsOnly() => WithEmailAsync(async w =>
    {
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        w.MoveOn(TimeSpan.FromDays(7));
        LiveClient[] supervisors = [await ConnectAsync(await w.HudaAsync()), await ConnectAsync(await w.LaylaAsync())];
        LiveClient[] others = [await ConnectAsync(await w.AhmedAsync()), await ConnectAsync(await w.HindAsync())];

        await RunInboxJobAsync();
        await RunInboxJobAsync();
        await WriteAsync(await w.OmarAsync(), id, "رد");

        foreach (LiveClient live in supervisors)
        {
            LiveItem overdue = await live.SkipToAsync("conversationOverdue");
            Assert.Equal(["conversationId"], Properties(overdue.Data));
            Assert.Equal(id, overdue.Guid("conversationId"));
            await live.NextAsync("messagePosted");
        }

        // The first they hear is the answer.
        foreach (LiveClient live in others)
        {
            await live.NextAsync("messagePosted");
        }
    });

    [Fact]
    public async Task WithTheMainChannelOfTheStart_ItGoesBySms_ToASupervisorWhoHasAPhone()
    {
        using ConversationWorld w = await WorldAsync();
        await SchoolWorld.SendAsync(await w.HudaAsync(), HttpMethod.Put, "/api/v1/identity/me", new { fullName = "huda", phoneNumber = "0505550607" }, HttpStatusCode.OK);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        w.MoveOn(TimeSpan.FromDays(7));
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
        HttpClient khaled = await w.KhaledAsync();
        await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync());
        await OpenQuestionAsync(khaled, w.Student);
        w.MoveOn(TimeSpan.FromDays(7));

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
