using System.Text.Json;
using Conversations.Contracts;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Conversations;

/// <summary>A conversation that waits for a Supervisor longer than the response time is overdue: marked for the Supervisors
/// and the Organization Administrator, and nothing a guardian sees. School is from Sunday to Thursday, unless a test says otherwise.</summary>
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
        Assert.True(await IsMarkedAsync(await w.AhmedAsync(), Jeddah));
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

        // The next question waits from its own message, Tuesday 15:00, and not from the answer at 11:00.
        w.MoveTo(DayOfWeek.Tuesday, 15);
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        w.MoveTo(DayOfWeek.Thursday, 14);
        await MarkIsAsync(w, false);
        w.MoveTo(DayOfWeek.Thursday, 16);
        await MarkIsAsync(w, true);
        await CloseAsync(await w.HudaAsync(), id);
        await MarkIsAsync(w, false);

        // And so does the one that opens it again: from Sunday 12:00, and not from the closing on Thursday.
        w.MoveTo(DayOfWeek.Sunday, 12);
        await WriteAsync(await w.KhaledAsync(), id, "سؤال ثالث");
        w.MoveTo(DayOfWeek.Tuesday, 11);
        await MarkIsAsync(w, false);
        w.MoveTo(DayOfWeek.Tuesday, 13);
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
            Assert.Equal(["id", "kind", "student", "branchId", "title", "status", "openedBy", "openedAt", "canWrite", "canHideMessages", "canReadAudit", "messages",
                "canManageMembers", "members", "lines", "canActOnHistory", "isHidden"],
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

        IReadOnlyList<OverdueConversation> overdue = await OverdueAsync();
        Assert.Equal([(first, "الأول", w.Student), (second, "الثاني", w.OtherStudent)], overdue.Select(c => (c.Id, c.Title, c.Student.Id)));
        Assert.True(overdue[0].WaitingSince < overdue[1].WaitingSince);

        await SetResponseTimeAsync(await w.HudaAsync(), null);
        Assert.Empty(await OverdueAsync());

        // What builds the list asks in code: there is no route for it.
        async Task<IReadOnlyList<OverdueConversation>> OverdueAsync()
        {
            await using AsyncServiceScope services = Factory.Services.CreateAsyncScope();
            return await services.ServiceProvider.GetRequiredService<IOverdueConversations>().GetAsync(Riyadh);
        }
    }

    [Fact]
    public async Task AnOverdueConversation_IsOnTheAttentionListOfItsBranch_UntilItIsAnswered()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Assert.Empty(await ListedAsync());

        w.MoveTo(DayOfWeek.Tuesday, 11);
        JsonElement item = Assert.Single(await ListedAsync());
        Assert.Equal((id, w.Student, true), (item.GetProperty("subjectId").GetGuid(), Id(item.GetProperty("student")), item.GetProperty("iepId").ValueKind == JsonValueKind.Null));

        // Another response time counts at once, as in the inbox.
        await SetResponseTimeAsync(await w.HudaAsync(), null);
        Assert.Empty(await ListedAsync());
        await SetResponseTimeAsync(await w.HudaAsync(), 3);
        Assert.Empty(await ListedAsync());
        await SetResponseTimeAsync(await w.HudaAsync(), 2);
        Assert.Single(await ListedAsync());

        await WriteAsync(await w.HudaAsync(), id, "رد");
        Assert.Empty(await ListedAsync());

        async Task<JsonElement[]> ListedAsync() =>
        [
            .. (await (await (await w.HudaAsync()).GetAsync(TestApi.Url("/api/v1/iep/attention-list"))).ReadAsync<JsonElement>())
                .GetProperty("waitsForDecision").EnumerateArray().Where(i => Text(i, "kind") == "OverdueConversation"),
        ];
    }

    [Fact]
    public async Task InTheNumbersOfABranch_EachOverdueConversationCounts_AlsoTwoAboutOneStudent()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid first = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Assert.Equal(0, await CountAsync());

        w.MoveTo(DayOfWeek.Tuesday, 11);
        Assert.Equal(2, await CountAsync());
        await WriteAsync(await w.HudaAsync(), first, "رد");
        Assert.Equal(1, await CountAsync());

        async Task<int> CountAsync() =>
            (await (await (await w.HudaAsync()).GetAsync(TestApi.Url("/api/v1/iep/overview/branches"))).ReadAsync<JsonElement>()).EnumerateArray()
                .Single(b => b.GetProperty("branchId").GetGuid() == Riyadh).GetProperty("overdueConversations").GetInt32();
    }

    /// <summary>A stored id may be unknown on the host that reads it, which has a list of time zones of its own.</summary>
    [Fact]
    public async Task ATimeZoneTheHostDoesNotKnow_CountsAsTheOneInRiyadh()
    {
        using ConversationWorld w = await WorldAsync();
        await Factory.ExecuteAsync("""
            insert into configuration.setting_values ("Id", "DefinitionKey", "ScopeLevel", "ScopeId", "Value", "UpdatedAt")
            values (gen_random_uuid(), 'localization.timeZone', 'Branch', @branch, '"Nowhere/Unknown"', now())
            """, ("branch", Riyadh));

        // The Friday does not count, so it waits from midnight in Riyadh: 21:00 on Saturday in UTC.
        w.MoveTo(DayOfWeek.Friday, 10);
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        w.MoveTo(DayOfWeek.Monday, 23);
        await MarkIsAsync(w, false);
        w.MoveTo(DayOfWeek.Tuesday, 1);
        await MarkIsAsync(w, true);
    }

    /// <summary>What each Supervisor of Riyadh, the Head Supervisor and the Organization Administrator see on the one conversation in its inbox.</summary>
    private async Task MarkIsAsync(ConversationWorld w, bool expected)
    {
        foreach (HttpClient reader in new[] { await w.HudaAsync(), await w.OmarAsync(), await w.LaylaAsync(), await w.AhmedAsync() })
        {
            Assert.Equal(expected, await IsMarkedAsync(reader, Riyadh));
        }
    }

    private static async Task<bool> IsMarkedAsync(HttpClient client, Guid branchId) =>
        Assert.Single(await BranchInboxAsync(client, branchId)).GetProperty("isOverdue").GetBoolean();
}
