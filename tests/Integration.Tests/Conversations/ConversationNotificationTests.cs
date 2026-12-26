using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>Who is told about a message, and where: guardians in-app and on the main channel (the console until a
/// provider), Supervisors in-app only, the author never. The main channel carries a link, not the message.</summary>
public sealed class ConversationNotificationTests(ApiFactory factory) : ConversationTestBase(factory)
{
    /// <summary>The channels outside the app that the user's conversation notifications were sent to, also when it failed (a
    /// Supervisor without a phone, for example, leaves no line on the console).</summary>
    private static async Task<string[]> OutsideChannelsAsync(ConversationWorld w, Guid userId)
    {
        JsonElement log = await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Get, "/api/v1/notifications/deliveries?pageSize=100", null, HttpStatusCode.OK);
        return [.. Items(log).Where(d => Text(d, "templateKey") == MessagePosted && d.GetProperty("userId").GetGuid() == userId)
            .Select(d => Text(d, "channel")!).Order(StringComparer.Ordinal)];
    }

    /// <summary>The main-channel messages about the conversation.</summary>
    private string[] MainChannel(Guid conversation) =>
        [.. Factory.Console.Lines.Where(l => l.Contains(conversation.ToString(), StringComparison.Ordinal)
            && l.Contains("[notifications:console]", StringComparison.Ordinal))];

    [Fact]
    public async Task ASupervisorsMessage_ReachesEachGuardianWithAccess_InAppAndOnTheMainChannel()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, "عنوان السؤال", "نص الأب"));
        await Factory.ProcessOutboxAsync();
        Assert.Empty(MainChannel(id));

        await WriteAsync(await w.HudaAsync(), id, "نص المشرفة السري");
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient guardian in new[] { await w.KhaledAsync(), await w.HindAsync() })
        {
            JsonElement told = Assert.Single(await ToldAsync(guardian));
            Assert.Equal($"/conversations/{id}", Text(told, "link"));
            Assert.Equal(w.Student, told.GetProperty("studentId").GetGuid());
            Assert.Contains("عنوان السؤال", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.Contains("عنوان السؤال", Text(told, "bodyEn"), StringComparison.Ordinal);
        }

        Assert.Equal(["Sms"], await OutsideChannelsAsync(w, w.KhaledId));
        Assert.Equal(["Sms"], await OutsideChannelsAsync(w, w.HindId));
        string[] sent = MainChannel(id);
        Assert.Equal(2, sent.Length);
        Assert.Single(sent, l => l.Contains($"Sms to +9665******{ConversationWorld.KhaledPhoneEnd} ", StringComparison.Ordinal));
        Assert.Single(sent, l => l.Contains($"Sms to +9665******{ConversationWorld.HindPhoneEnd} ", StringComparison.Ordinal));
        Assert.All(sent, l =>
        {
            Assert.Matches($"https?://[^ ]+/conversations/{id}", l);
            Assert.DoesNotContain("نص المشرفة السري", l, StringComparison.Ordinal);
            Assert.DoesNotContain("عنوان السؤال", l, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AGuardianWithoutAccess_IsToldNowhere()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();

        Assert.Empty(await ToldAsync(await w.MaryamAsync()));
        Assert.NotEmpty(MainChannel(id));
        Assert.DoesNotContain(MainChannel(id), l => l.Contains($"******{ConversationWorld.MaryamPhoneEnd} ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AGuardiansMessage_ReachesEachSupervisorOfTheBranch_InAppOnly()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(await w.HudaAsync()));
        Assert.Single(await ToldAsync(await w.OmarAsync()));

        await WriteAsync(await w.HindAsync(), id, "سؤال آخر");
        await Factory.ProcessOutboxAsync();

        Assert.Equal(2, (await ToldAsync(await w.HudaAsync())).Length);
        Assert.Equal(2, (await ToldAsync(await w.OmarAsync())).Length);
        Assert.Empty(await OutsideChannelsAsync(w, w.HudaId));
        Assert.Empty(await OutsideChannelsAsync(w, w.OmarId));
        Assert.Empty(MainChannel(id));

        foreach (HttpClient other in new[]
        {
            await w.KhaledAsync(), await w.HindAsync(), await w.ReemAsync(), await w.LaylaAsync(), await w.SaraAsync(),
            await w.NoraAsync(), await w.CareTeamMemberAsync(),
        })
        {
            Assert.Empty(await ToldAsync(other));
        }
    }

    [Fact]
    public async Task AMessageDeletedOrHiddenBeforeAnyoneIsTold_IsToldToNobody()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(await w.HudaAsync()));

        await DeleteAsync(await w.HudaAsync(), id, Id(await WriteAsync(await w.HudaAsync(), id, "رد خاطئ")));
        await HideAsync(await w.HudaAsync(), id, Id(await WriteAsync(await w.HindAsync(), id, "كلام مسيء")));
        await Factory.ProcessOutboxAsync();

        Assert.Empty(await ToldAsync(await w.KhaledAsync()));
        Assert.Empty(await ToldAsync(await w.HindAsync()));
        Assert.Empty(MainChannel(id));
        Assert.Single(await ToldAsync(await w.HudaAsync()));
    }

    [Fact]
    public async Task TheAuthor_IsNeverToldAboutTheirOwnMessage()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(await w.KhaledAsync()));

        // Huda was told about the question once; her own reply adds nothing, for her or for Omar.
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(await w.HudaAsync()));
        Assert.Single(await ToldAsync(await w.OmarAsync()));
    }

    [Fact]
    public async Task ASupervisorWhoIsAlsoAGuardian_IsToldAboutAnotherGuardiansMessage_OnceAndInAppOnly()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();

        Assert.Single(await ToldAsync(await w.HudaAsync()));
        Assert.Single(await ToldAsync(await w.OmarAsync()));
        Assert.Empty(await ToldAsync(await w.HindAsync()));

        // She still writes as a guardian, so Omar is told; she is not, on either side.
        Assert.Equal("Guardian", Text(await WriteAsync(await w.HudaAsync(), id, "إضافة هدى"), "authorRole"));
        await Factory.ProcessOutboxAsync();

        Assert.Single(await ToldAsync(await w.HudaAsync()));
        Assert.Equal(2, (await ToldAsync(await w.OmarAsync())).Length);
        Assert.Empty(await ToldAsync(await w.KhaledAsync()));
        Assert.Empty(await ToldAsync(await w.HindAsync()));
        Assert.Empty(await OutsideChannelsAsync(w, w.HudaId));
        Assert.Empty(await OutsideChannelsAsync(w, w.OmarId));
        Assert.Empty(MainChannel(id));
    }

    [Fact]
    public async Task ASupervisorWhoIsAlsoAGuardian_IsToldAboutASupervisorsMessage_OnceAsAGuardian()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        int before = (await ToldAsync(await w.HudaAsync())).Length;

        await WriteAsync(await w.OmarAsync(), id, "رد عمر");
        await Factory.ProcessOutboxAsync();

        Assert.Equal(before + 1, (await ToldAsync(await w.HudaAsync())).Length);
        Assert.Equal(["Sms"], await OutsideChannelsAsync(w, w.HudaId));
        Assert.Single(await ToldAsync(await w.KhaledAsync()));
        Assert.Single(await ToldAsync(await w.HindAsync()));
        Assert.Single(await ToldAsync(await w.OmarAsync()));
    }

    [Fact]
    public async Task AGuardianWhoseAccountIsDeactivated_IsToldNowhere()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/identity/users/{w.HindId}/deactivate", null, HttpStatusCode.NoContent);

        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();

        Assert.Empty(await OutsideChannelsAsync(w, w.HindId));
        Assert.Contains($"******{ConversationWorld.KhaledPhoneEnd} ", Assert.Single(MainChannel(id)), StringComparison.Ordinal);
        Assert.Single(await ToldAsync(await w.KhaledAsync()));

        // Her in-app list can be read again once the account is active: nothing was put in it meanwhile.
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/identity/users/{w.HindId}/activate", null, HttpStatusCode.NoContent);
        Assert.Empty(await ToldAsync(await w.HindAsync()));
    }

    [Theory]
    [InlineData("WhatsApp", "+9665******" + ConversationWorld.KhaledPhoneEnd, "+9665******" + ConversationWorld.HindPhoneEnd)]
    [InlineData("Email", "k***@parents.test", "h***@parents.test")]
    public async Task OnEveryOtherMainChannelToo_TheMessageCarriesTheLink_AndNoneOfTheText(string channel, string khaled, string hind)
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, "عنوان السؤال", "نص الأب السري"));
        await SetMainChannelAsync(ahmed, channel);
        try
        {
            await WriteAsync(await w.HudaAsync(), id, "نص المشرفة السري");
            await Factory.ProcessOutboxAsync();
        }
        finally
        {
            await SetMainChannelAsync(ahmed, "Sms");
        }

        Assert.Equal([channel], await OutsideChannelsAsync(w, w.KhaledId));
        Assert.Equal([channel], await OutsideChannelsAsync(w, w.HindId));
        string[] sent = MainChannel(id);
        Assert.Equal(2, sent.Length);
        Assert.Single(sent, l => l.Contains($"{channel} to {khaled} ", StringComparison.Ordinal));
        Assert.Single(sent, l => l.Contains($"{channel} to {hind} ", StringComparison.Ordinal));
        Assert.All(sent, l => Assert.Matches($"https?://[^ ]+/conversations/{id}", l));
        Assert.All(Factory.Console.Lines, l =>
        {
            Assert.DoesNotContain("السري", l, StringComparison.Ordinal);
            Assert.DoesNotContain("عنوان السؤال", l, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ACareTeamMembersMessage_ReachesTheGuardiansInAppAndOnTheMainChannel_AndTheSupervisorsInApp()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        // Of the question, written before they were added, they are not told although nobody was yet.
        await Factory.ProcessOutboxAsync();

        await WriteAsync(await w.CareTeamMemberAsync(), id, "نص المعلمة السري");
        await Factory.ProcessOutboxAsync();

        Assert.Single(await ToldAsync(await w.KhaledAsync()));
        Assert.Single(await ToldAsync(await w.HindAsync()));
        Assert.Equal(["Sms"], await OutsideChannelsAsync(w, w.KhaledId));
        Assert.Equal(["Sms"], await OutsideChannelsAsync(w, w.HindId));
        string[] sent = MainChannel(id);
        Assert.Equal(2, sent.Length);
        Assert.All(sent, l =>
        {
            Assert.Matches($"https?://[^ ]+/conversations/{id}", l);
            Assert.DoesNotContain("السري", l, StringComparison.Ordinal);
        });
        Assert.Equal(2, (await ToldAsync(await w.HudaAsync())).Length);
        Assert.Empty(await OutsideChannelsAsync(w, w.HudaId));
        Assert.Empty(await ToldAsync(await w.CareTeamMemberAsync()));
        Assert.Empty(await ToldAsync(await w.MaryamAsync()));
        Assert.Empty(await ToldAsync(await w.LaylaAsync()));
    }

    [Fact]
    public async Task ACareTeamMember_IsToldOnceWhenAdded_ThenOfEachMessage_WhileTheyAreInTheConversation()
    {
        using ConversationWorld w = await WorldAsync();
        const string added = "conversations.member_added";
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, "عنوان السؤال"));
        Guid other = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId, "Read");
        await SetPermissionAsync(await w.HudaAsync(), id, w.CareTeamMemberId, "ReadAndWrite");
        await Factory.ProcessOutboxAsync();

        HttpClient member = await w.CareTeamMemberAsync();
        JsonElement told = Assert.Single(await ToldAsync(member, added));
        Assert.Equal($"/conversations/{id}", Text(told, "link"));
        Assert.Equal("staff", Text(told, "portal"));
        Assert.All(["bodyAr", "bodyEn"], body => Assert.Contains("عنوان السؤال", Text(told, body), StringComparison.Ordinal));
        Assert.Empty(await ToldAsync(member));

        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await WriteAsync(await w.KhaledAsync(), other, "سؤال");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([$"/conversations/{id}", $"/conversations/{id}"], (await ToldAsync(member)).Select(n => Text(n, "link")));

        await RemoveMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        await Factory.ProcessOutboxAsync();
        Assert.Equal(2, (await ToldAsync(member)).Length);
        Assert.Single(await ToldAsync(member, added));
        Assert.Empty(await OutsideChannelsAsync(w, w.CareTeamMemberId));

        // Added and removed before anyone is told, and then added again: told of the last time only.
        await AddMemberAsync(await w.HudaAsync(), other, w.CareTeamMemberId);
        await RemoveMemberAsync(await w.HudaAsync(), other, w.CareTeamMemberId);
        await AddMemberAsync(await w.HudaAsync(), other, w.CareTeamMemberId);
        await Factory.ProcessOutboxAsync();
        Assert.Equal(2, (await ToldAsync(member, added)).Length);
    }

    [Fact]
    public async Task TheHeadSupervisor_IsToldInApp_OfWhatFollowsInAConversationTheyWroteIn()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid other = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await WriteAsync(layla, id, "رد ليلى");
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(layla));

        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        await WriteAsync(await w.HudaAsync(), id, "رد هدى");
        await WriteAsync(await w.KhaledAsync(), other, "سؤال");
        await Factory.ProcessOutboxAsync();

        Assert.Equal([$"/conversations/{id}", $"/conversations/{id}"], (await ToldAsync(layla)).Select(n => Text(n, "link")));
        Assert.Empty(await OutsideChannelsAsync(w, await Factory.UserIdAsync("layla@masara.test")));
    }

    [Fact]
    public async Task AReplyOfASupervisor_HandlesTheMessageForEverySupervisorOfTheBranch_InThatConversationOnly()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid other = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HindAsync(), id, "إضافة");
        await Factory.ProcessOutboxAsync();
        HttpClient omar = await w.OmarAsync();
        Assert.Equal(3, await UnreadAsync(omar));

        // One that was read is not answered yet: it is handled too.
        await SchoolWorld.SendAsync(omar, HttpMethod.Post, $"/api/v1/notifications/me/{Id((await ToldAsync(omar))[0])}/read", null, HttpStatusCode.NoContent);
        Assert.Equal([false, false], await HandledAsync(omar, id));

        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient supervisor in new[] { omar, await w.HudaAsync(), await w.HessaAsync() })
        {
            Assert.Equal([true, true], await HandledAsync(supervisor, id));
            Assert.Equal([false], await HandledAsync(supervisor, other));
            Assert.Equal(1, await UnreadAsync(supervisor));
        }

        // The guardians still have the answer to read.
        foreach (HttpClient guardian in new[] { await w.KhaledAsync(), await w.HindAsync() })
        {
            JsonElement answer = Assert.Single(await ToldAsync(guardian));
            Assert.False(IsSet(answer, "handledAt"));
            Assert.False(IsSet(answer, "readAt"));
        }
    }

    [Fact]
    public async Task AReplyOfTheHeadSupervisor_AndClosing_HandleItToo()
    {
        using ConversationWorld w = await WorldAsync();
        Guid replied = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid closed = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();

        await WriteAsync(await w.LaylaAsync(), replied, "رد");
        await CloseAsync(await w.HudaAsync(), closed);
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await HandledAsync(await w.OmarAsync(), replied));
        Assert.Equal([true], await HandledAsync(await w.OmarAsync(), closed));
        Assert.Equal(0, await UnreadAsync(await w.OmarAsync()));
    }

    [Fact]
    public async Task AMessageAfterTheAnswer_IsTold_AndIsNotHandled()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.OmarAsync() })
        {
            Assert.Equal([false, true], await HandledAsync(supervisor, id));
            Assert.Equal(1, await UnreadAsync(supervisor));
        }
    }

    [Fact]
    public async Task AnAnswerThatIsDealtWithOnlyAfterTheNextMessage_LeavesThatOneWaiting()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await PutOffAsync("ConversationAnswered");
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([false, false], await HandledAsync(await w.OmarAsync(), id));

        await MakeDueAsync("ConversationAnswered");
        await Factory.ProcessOutboxAsync();

        Assert.Equal([false, true], await HandledAsync(await w.OmarAsync(), id));
    }

    [Fact]
    public async Task AReplyBeforeTheSupervisorsWereTold_LeavesTheMessageHandled()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await HandledAsync(await w.OmarAsync(), id));
        Assert.Equal(0, await UnreadAsync(await w.OmarAsync()));
    }

    [Fact]
    public async Task AMessageThatIsToldOnlyAfterItsAnswerWasDealtWith_IsHandled()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await PutOffAsync("MessagePosted");
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(await w.OmarAsync()));

        await MakeDueAsync("MessagePosted");
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await HandledAsync(await w.OmarAsync(), id));
        Assert.Equal(0, await UnreadAsync(await w.OmarAsync()));
    }

    [Fact]
    public async Task HandlingItTwice_ChangesNothing()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();
        string before = Assert.Single(await ToldAsync(await w.OmarAsync())).GetRawText();

        // As when the host stopped before it could note the first time.
        Assert.Equal(1, await Factory.ExecuteAsync("delete from shared.inbox_messages where handler_name like '%ConversationAnsweredHandler'"));
        Assert.Equal(1, await Factory.ExecuteAsync("""
            update shared.outbox_messages set processed_utc = null, next_attempt_utc = occurred_utc where type like '%.ConversationAnswered,%'
            """));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await Factory.ProcessOutboxAsync();

        Assert.Equal(before, Assert.Single(await ToldAsync(await w.OmarAsync())).GetRawText());
    }

    [Fact]
    public async Task ACareTeamMembersMessage_OrAnEdit_HandlesNothing_AndAReplyHandlesTheMembersMessageToo()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        JsonElement opened = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(opened);
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await WriteAsync(await w.CareTeamMemberAsync(), id, "ملاحظة");
        await EditAsync(await w.KhaledAsync(), id, Id(Messages(opened)[0]), "سؤال أوضح");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([false, false], await HandledAsync(await w.OmarAsync(), id));

        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([true, true], await HandledAsync(await w.OmarAsync(), id));

        // It waits for a guardian now, and still does after the member wrote. A reply and closing handle it all the same.
        await WriteAsync(await w.CareTeamMemberAsync(), id, "ملاحظة أخرى");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([false, true, true], await HandledAsync(await w.OmarAsync(), id));
        await WriteAsync(await w.HudaAsync(), id, "رد آخر");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([true, true, true], await HandledAsync(await w.OmarAsync(), id));

        await WriteAsync(await w.CareTeamMemberAsync(), id, "ملاحظة أخيرة");
        await Factory.ProcessOutboxAsync();
        await CloseAsync(await w.HudaAsync(), id);
        await Factory.ProcessOutboxAsync();
        Assert.Equal([true, true, true, true], await HandledAsync(await w.OmarAsync(), id));

        // Nobody else's are: the member and the guardians have the replies to read.
        Assert.All(await HandledAsync(await w.CareTeamMemberAsync(), id), Assert.False);
        Assert.All(await HandledAsync(await w.KhaledAsync(), id), Assert.False);
    }

    [Fact]
    public async Task AStudentWhoLeaves_AndAHiddenConversation_LeaveNothingToHandle()
    {
        using ConversationWorld w = await WorldAsync();
        Guid hidden = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid ofStudentWhoLeft = Id(await OpenQuestionAsync(await w.MaryamAsync(), w.OtherStudent));
        await Factory.ProcessOutboxAsync();

        await HideConversationAsync(await w.LaylaAsync(), hidden);
        await SetStatusAsync(w, w.OtherStudent, "Withdrawn");
        // The second time for what the student's event leads to.
        await Factory.ProcessOutboxAsync();
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await HandledAsync(await w.OmarAsync(), hidden));
        Assert.Equal([true], await HandledAsync(await w.OmarAsync(), ofStudentWhoLeft));
        Assert.Equal(0, await UnreadAsync(await w.OmarAsync()));

        // Moving a conversation to a student who left closes it.
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.OtherStudent, new { userId = w.KhaledId, link = new { relation = "Uncle", hasAccess = true } });
        Guid moved = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Assert.Equal(1, await UnreadAsync(await w.OmarAsync()));
        await MoveAsync(await w.LaylaAsync(), moved, w.OtherStudent);
        await Factory.ProcessOutboxAsync();
        Assert.Equal([true], await HandledAsync(await w.OmarAsync(), moved));
        Assert.Equal(0, await UnreadAsync(await w.OmarAsync()));
    }

    [Fact]
    public async Task ASupervisorWhoIsAlsoAGuardian_KeepsTheAnswerToRead_WhenTheMessageBeforeItIsHandled()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        int unread = await UnreadAsync(await w.HudaAsync());
        await WriteAsync(await w.OmarAsync(), id, "رد عمر");
        await Factory.ProcessOutboxAsync();

        // One less and one more.
        Assert.Equal([false, true], await HandledAsync(await w.HudaAsync(), id));
        Assert.Equal(unread, await UnreadAsync(await w.HudaAsync()));
    }

    [Fact]
    public async Task ReadingTheConversation_MarksItsNotificationsRead_ForThatPersonOnly()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        JsonElement opened = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(opened);
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await Factory.ProcessOutboxAsync();

        await LiveTestBase.ReadUpToAsync(await w.HudaAsync(), id, Id(Messages(opened)[0]));
        await Factory.ProcessOutboxAsync();

        // Huda has the other conversation left, Omar both. Reading handles nothing.
        Assert.Equal(1, await UnreadAsync(await w.HudaAsync()));
        Assert.Equal(2, await UnreadAsync(await w.OmarAsync()));
        Assert.Equal([false], await HandledAsync(await w.HudaAsync(), id));

        // The same for a guardian, whose reading is recorded too, and for a care team member.
        Guid reply = Id(await WriteAsync(await w.OmarAsync(), id, "رد"));
        await Factory.ProcessOutboxAsync();
        int before = await UnreadAsync(await w.HindAsync());
        foreach ((HttpClient reader, int ofIt) in new[] { (await w.KhaledAsync(), 1), (await w.CareTeamMemberAsync(), 2) })
        {
            int unread = await UnreadAsync(reader);
            await LiveTestBase.ReadUpToAsync(reader, id, reply);
            await Factory.ProcessOutboxAsync();
            Assert.Equal(unread - ofIt, await UnreadAsync(reader));
        }

        Assert.Equal(before, await UnreadAsync(await w.HindAsync()));
    }

    [Fact]
    public async Task ReadingThatIsDealtWithLate_LeavesWhatWasToldMeanwhileUnread()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement opened = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(opened);
        await Factory.ProcessOutboxAsync();
        await LiveTestBase.ReadUpToAsync(await w.HudaAsync(), id, Id(Messages(opened)[0]));
        await PutOffAsync("ConversationRead");
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        await Factory.ProcessOutboxAsync();

        await MakeDueAsync("ConversationRead");
        await Factory.ProcessOutboxAsync();

        Assert.Equal([false, true], await ReadAsync(await w.HudaAsync(), id));
    }

    [Fact]
    public async Task AMessageReadOnAnOpenPage_BeforeItIsTold_IsRead()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement opened = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(opened);
        await LiveTestBase.ReadUpToAsync(await w.HudaAsync(), id, Id(Messages(opened)[0]));

        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await ReadAsync(await w.HudaAsync(), id));
        Assert.Equal([false], await ReadAsync(await w.OmarAsync(), id));
    }

    [Fact]
    public async Task AMessageToldOnlyAfterItWasRead_IsRead_WhenTheConversationIsOpenedAgain()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Guid reply = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        await PutOffAsync("MessagePosted");
        await LiveTestBase.ReadUpToAsync(await w.KhaledAsync(), id, reply);
        await Factory.ProcessOutboxAsync();
        await MakeDueAsync("MessagePosted");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([false], await ReadAsync(await w.KhaledAsync(), id));

        await LiveTestBase.ReadUpToAsync(await w.KhaledAsync(), id, reply);
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await ReadAsync(await w.KhaledAsync(), id));
    }

    [Theory]
    [InlineData("second answer")]
    [InlineData("closed")]
    [InlineData("hidden")]
    [InlineData("14 days")]
    [InlineData("student left")]
    public async Task ASupervisorWhoIsAlsoAGuardian_KeepsTheAnswerToRead_WhateverFollowsIt(string what)
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.OmarAsync(), id, "رد عمر");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([false, true], await HandledAsync(await w.HudaAsync(), id));

        switch (what)
        {
            case "second answer":
                await WriteAsync(await w.OmarAsync(), id, "رد آخر");
                break;
            case "closed":
                await CloseAsync(await w.OmarAsync(), id);
                break;
            case "hidden":
                await HideConversationAsync(await w.LaylaAsync(), id);
                break;
            case "14 days":
                w.MoveOn(TimeSpan.FromDays(14));
                await RunInboxJobAsync();
                break;
            default:
                await SetStatusAsync(w, w.Student, "Withdrawn");
                await Factory.ProcessOutboxAsync();
                break;
        }

        await Factory.ProcessOutboxAsync();

        bool[] kept = what == "second answer" ? [false, false, true] : [false, true];
        Assert.Equal(kept, await HandledAsync(await w.HudaAsync(), id));
        Assert.All(await ReadAsync(await w.HudaAsync(), id), Assert.False);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InAClosedConversation_AMembersMessage_IsHandledByAReply_AndByClosingAgain(bool closes)
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = await ClosedWithMemberAsync(w);
        await WriteAsync(await w.CareTeamMemberAsync(), id, "ملاحظة");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([false, true], await HandledAsync(await w.OmarAsync(), id));

        await AnswerAsync(await w.HudaAsync(), id, closes);
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true, true], await HandledAsync(await w.OmarAsync(), id));
        Assert.Equal("Closed", Text(await ReadConversationAsync(await w.OmarAsync(), id), "status"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InAClosedConversation_AMembersMessageToldOnlyAfterTheAnswer_IsHandled(bool closes)
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = await ClosedWithMemberAsync(w);
        await WriteAsync(await w.CareTeamMemberAsync(), id, "ملاحظة");
        await PutOffAsync("MessagePosted");
        await AnswerAsync(await w.HudaAsync(), id, closes);
        await Factory.ProcessOutboxAsync();

        await MakeDueAsync("MessagePosted");
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true, true], await HandledAsync(await w.OmarAsync(), id));
    }

    [Fact]
    public async Task ASupervisorWhoIsAlsoAGuardian_IsToldOfTheMessageOnlyAfterItsAnswer_AndHasOnlyTheAnswerLeft()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await PutOffAsync("MessagePosted");
        await WriteAsync(await w.OmarAsync(), id, "رد عمر");
        await Factory.ProcessOutboxAsync();
        await MakeDueAsync("MessagePosted");
        await Factory.ProcessOutboxAsync();

        // The question was told last, so it is on top.
        Assert.Equal([true, false], await HandledAsync(await w.HudaAsync(), id));
    }

    [Fact]
    public async Task AMessage_ItsAnswer_AndTheNextMessage_AllBeforeAnyoneIsTold_LeaveOnlyTheNextOneWaiting()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        await Factory.ProcessOutboxAsync();

        Assert.Equal([false, true], await HandledAsync(await w.OmarAsync(), id));
    }

    [Fact]
    public async Task ClosingByItselfAfter14Days_HandlesWhatAMemberWroteMeanwhile()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await WriteAsync(await w.CareTeamMemberAsync(), id, "ملاحظة");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([false, true], await HandledAsync(await w.OmarAsync(), id));

        w.MoveOn(TimeSpan.FromDays(14));
        await RunInboxJobAsync();
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true, true], await HandledAsync(await w.OmarAsync(), id));
    }

    /// <summary>A closed conversation with the care team member in it, about which everyone has been told.</summary>
    private async Task<Guid> ClosedWithMemberAsync(ConversationWorld w)
    {
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await CloseAsync(await w.HudaAsync(), id);
        await Factory.ProcessOutboxAsync();
        return id;
    }

    private static Task AnswerAsync(HttpClient supervisor, Guid id, bool closes) =>
        closes ? CloseAsync(supervisor, id) : WriteAsync(supervisor, id, "رد");

    /// <summary>As when handling the event failed: it waits, and those after it go first.</summary>
    private Task PutOffAsync(string @event) => SetNextAttemptAsync(@event, "'infinity'");

    private Task MakeDueAsync(string @event) => SetNextAttemptAsync(@event, "occurred_utc");

    private async Task SetNextAttemptAsync(string @event, string to) =>
        Assert.Equal(1, await Factory.ExecuteAsync($"""
            update shared.outbox_messages set next_attempt_utc = {to} where processed_utc is null and type like '%.{@event},%'
            """));

    /// <summary>Huda, a Supervisor of the branch, becomes a guardian of the student too, with access.</summary>
    private static async Task MakeHudaAGuardianAsync(ConversationWorld w) =>
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });

    private static Task<JsonElement> SetMainChannelAsync(HttpClient client, string channel) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, "/api/v1/configuration/settings/notifications.primaryChannel/global", new { value = channel }, HttpStatusCode.OK);
}
