using System.Globalization;
using System.Net;
using System.Text.Json;
using Conversations.Contracts;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Conversations;

/// <summary>A conversation that waits for a Supervisor longer than the response time is overdue: marked for the Supervisors,
/// and nothing a guardian sees. School is from Sunday to Thursday, unless a test says otherwise.</summary>
public sealed class OverdueTests(ApiFactory factory) : LiveTestBase(factory)
{
    [Fact]
    public async Task AfterTwoWorkingDays_ItIsMarkedInTheInbox_AndStillWaitsForASupervisor()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);

        w.MoveTo(DayOfWeek.Tuesday, 9);
        await MarkIsAsync(w, false);

        w.MoveTo(DayOfWeek.Tuesday, 11);
        await MarkIsAsync(w, true);
        Assert.Equal("WaitingForSupervisor", Text(Assert.Single(await BranchInboxAsync(await w.HudaAsync(), Riyadh)), "status"));

        // For the Supervisors only: the Organization Administrator reads the same inbox without it.
        Assert.False(Assert.Single(await BranchInboxAsync(await w.AhmedAsync(), Riyadh)).TryGetProperty("isOverdue", out _));
    }

    [Fact]
    public async Task AWeekendAndADayOff_AreNotCounted_ByTheCalendarOfTheBranchItIsIn()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Wednesday, 10);
        HttpClient layla = await w.LaylaAsync();
        await SchoolWorld.AddDayOffAsync(layla, Riyadh, "إجازة", InDays(4));
        await SchoolWorld.SetSchoolDaysAsync(layla, Jeddah, [.. Enum.GetNames<DayOfWeek>()]);
        HttpClient khaled = await w.KhaledAsync();
        await OpenQuestionAsync(khaled, w.Student);
        await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync());

        // Jeddah has school every day.
        w.MoveTo(DayOfWeek.Friday, 9);
        Assert.False(await IsMarkedAsync(await w.ReemAsync(), Jeddah));
        w.MoveTo(DayOfWeek.Friday, 11);
        Assert.True(await IsMarkedAsync(await w.ReemAsync(), Jeddah));
        await MarkIsAsync(w, false);

        // In Riyadh, Thursday is the first day, and Monday the second: Sunday is the day off.
        w.MoveTo(DayOfWeek.Monday, 9);
        await MarkIsAsync(w, false);
        w.MoveTo(DayOfWeek.Monday, 11);
        await MarkIsAsync(w, true);
    }

    [Fact]
    public async Task TheMark_FollowsTheResponseTime_AndThereIsNoneWhileThatIsEmpty()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        w.MoveTo(DayOfWeek.Wednesday, 11);
        await MarkIsAsync(w, true);

        await SetResponseTimeAsync(await w.HudaAsync(), 4);
        await MarkIsAsync(w, false);
        await SetResponseTimeAsync(await w.HudaAsync(), 3);
        await MarkIsAsync(w, true);
        await SetResponseTimeAsync(await w.HudaAsync(), null);
        await MarkIsAsync(w, false);
    }

    [Fact]
    public async Task TheMark_EndsWithAnAnswerOrWithClosing_NotWithAnotherMessageOfAGuardian()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        w.MoveTo(DayOfWeek.Monday, 10);
        await WriteAsync(await w.HindAsync(), id, "إضافة");

        w.MoveTo(DayOfWeek.Tuesday, 11);
        await WriteAsync(await w.HindAsync(), id, "إضافة أخرى");
        await MarkIsAsync(w, true);
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await MarkIsAsync(w, false);

        // The next question waits from its own message.
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        w.MoveTo(DayOfWeek.Thursday, 10);
        await MarkIsAsync(w, false);
        w.MoveTo(DayOfWeek.Thursday, 12);
        await MarkIsAsync(w, true);
        await CloseAsync(await w.HudaAsync(), id);
        await MarkIsAsync(w, false);

        // And so does the one that opens it again: Thursday 12:00 to Monday 12:00.
        await WriteAsync(await w.KhaledAsync(), id, "سؤال ثالث");
        w.MoveTo(DayOfWeek.Monday, 11);
        await MarkIsAsync(w, false);
        w.MoveTo(DayOfWeek.Monday, 13);
        await MarkIsAsync(w, true);
    }

    [Fact]
    public async Task AGuardian_SeesNothingOfIt()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        w.MoveTo(DayOfWeek.Wednesday, 11);
        await MarkIsAsync(w, true);

        foreach (HttpClient guardian in new[] { await w.KhaledAsync(), await w.HindAsync() })
        {
            JsonElement item = Assert.Single(await MyConversationsAsync(guardian));
            Assert.Equal(["id", "kind", "student", "title", "status", "openedAt", "lastMessageAt"], Properties(item));
            JsonElement conversation = await ReadConversationAsync(guardian, id);
            Assert.Equal(["id", "kind", "student", "branchId", "title", "status", "openedBy", "openedAt", "canWrite", "canHideMessages", "canReadAudit", "messages"],
                Properties(conversation));
            Assert.Equal("WaitingForSupervisor", Text(conversation, "status"));
        }
    }

    [Fact]
    public async Task TheOverdueConversationsOfABranch_AreThereForItsAttentionList_TheOneThatWaitsLongestFirst()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 9);
        Guid first = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, "الأول"));
        Guid second = Id(await OpenQuestionAsync(await w.MaryamAsync(), w.OtherStudent, "الثاني"));
        Guid answered = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), answered, "رد");
        await OpenQuestionAsync(await w.KhaledAsync(), await w.AddKhaledsNephewInJeddahAsync());
        w.MoveTo(DayOfWeek.Tuesday, 11);
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);

        // Written in last, and still the one that waits longest.
        await WriteAsync(await w.KhaledAsync(), first, "إضافة");

        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.LaylaAsync() })
        {
            JsonElement[] overdue = await OverdueAsync(supervisor);
            Assert.Equal([(first, "الأول", w.Student), (second, "الثاني", w.OtherStudent)],
                overdue.Select(c => (Id(c), Text(c, "title")!, Id(c.GetProperty("student")))));
            Assert.All(overdue, c => Assert.Equal(["id", "student", "title", "waitingSince"], Properties(c)));
        }

        foreach (HttpClient outsider in new[]
        {
            await w.KhaledAsync(), await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.ReemAsync(), await w.AhmedAsync(),
            await w.PlatformAdministratorAsync(),
        })
        {
            await SchoolWorld.SendAsync(outsider, HttpMethod.Get, $"{Conversations}/branches/{Riyadh}/overdue", null, HttpStatusCode.NotFound);
        }

        // What builds the overview asks in code.
        await using (AsyncServiceScope services = Factory.Services.CreateAsyncScope())
        {
            Assert.Equal([first, second], (await services.ServiceProvider.GetRequiredService<IOverdueConversations>().GetAsync(Riyadh)).Select(c => c.Id));
        }

        await SetResponseTimeAsync(await w.HudaAsync(), null);
        Assert.Empty(await OverdueAsync(await w.HudaAsync()));

        async Task<JsonElement[]> OverdueAsync(HttpClient client) =>
            [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/branches/{Riyadh}/overdue", null, HttpStatusCode.OK)).EnumerateArray()];
    }

    /// <summary>The date in Riyadh that many days from now.</summary>
    private string InDays(int days) =>
        Factory.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(3)).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>What each Supervisor of Riyadh and the Head Supervisor see on the one conversation in its inbox.</summary>
    private async Task MarkIsAsync(ConversationWorld w, bool expected)
    {
        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.OmarAsync(), await w.LaylaAsync() })
        {
            Assert.Equal(expected, await IsMarkedAsync(supervisor, Riyadh));
        }
    }

    private static async Task<bool> IsMarkedAsync(HttpClient client, Guid branchId) =>
        Assert.Single(await BranchInboxAsync(client, branchId)).GetProperty("isOverdue").GetBoolean();
}
