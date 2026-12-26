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

    /// <summary>Huda, a Supervisor of the branch, becomes a guardian of the student too, with access.</summary>
    private static async Task MakeHudaAGuardianAsync(ConversationWorld w) =>
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });

    private static Task<JsonElement> SetMainChannelAsync(HttpClient client, string channel) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, "/api/v1/configuration/settings/notifications.primaryChannel/global", new { value = channel }, HttpStatusCode.OK);
}
