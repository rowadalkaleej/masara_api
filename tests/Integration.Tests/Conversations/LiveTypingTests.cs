using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace Integration.Tests.Conversations;

/// <summary>Who learns that somebody is writing, what they learn of them, and when it is over.</summary>
public sealed class LiveTypingTests(ApiFactory factory) : LiveTestBase(factory)
{
    [Fact]
    public async Task WhenAGuardianTypes_EverySupervisorSeesWhoItIs_AndTheOtherGuardianNothing()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        LiveClient hind = await ConnectAsync(await w.HindAsync());
        LiveClient[] supervisors = [await ConnectAsync(await w.HudaAsync()), await ConnectAsync(await w.OmarAsync()), await ConnectAsync(await w.LaylaAsync())];

        await TypeAsync(await w.KhaledAsync(), id);

        foreach (LiveClient live in supervisors)
        {
            LiveItem typing = await live.NextAsync("typing");
            Assert.Equal(id, typing.Guid("conversationId"));
            Assert.Equal("Guardian", Text(typing.Data, "role"));
            Assert.Equal(w.KhaledId, typing.Guid("userId"));
            Assert.Equal("خالد محمد علي التجريبي", Text(typing.Data, "name"));
            Assert.Equal(6, typing.Data.GetProperty("forSeconds").GetInt32());
        }

        // Neither guardian heard of it: the next message is the first thing they hear.
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await khaled.NextAsync("messagePosted");
        await hind.NextAsync("messagePosted");
    }

    [Fact]
    public async Task WhenASupervisorTypes_AGuardianSeesThatASupervisorDoes_AndNothingElse()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient[] guardians = [await ConnectAsync(await w.KhaledAsync()), await ConnectAsync(await w.HindAsync())];
        LiveClient omar = await ConnectAsync(await w.OmarAsync());

        foreach ((HttpClient supervisor, string email) in new[]
        {
            (await w.HudaAsync(), "huda@masara.test"), (await w.LaylaAsync(), "layla@masara.test"),
        })
        {
            Guid userId = await Factory.UserIdAsync(email);
            await TypeAsync(supervisor, id);
            foreach (LiveClient live in guardians)
            {
                LiveItem typing = await live.NextAsync("typing");
                Assert.Equal($$"""{"conversationId":"{{id}}","role":"Supervisor","forSeconds":6}""", typing.Raw);
                Assert.DoesNotContain(userId.ToString(), typing.Raw, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(email.Split('@')[0], typing.Raw, StringComparison.OrdinalIgnoreCase);
            }
        }

        // The other Supervisors are on the same side.
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        await omar.NextAsync("messagePosted");
    }

    [Fact]
    public async Task Typing_EndsWhenTheMessageIsSent()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());

        await TypeAsync(await w.KhaledAsync(), id);
        await TypeAsync(await w.HindAsync(), id);
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");

        await huda.NextAsync("typing");
        await huda.NextAsync("typing");
        LiveItem over = await huda.NextAsync("typing");
        Assert.Equal((w.KhaledId, 0), (over.Guid("userId"), over.Data.GetProperty("forSeconds").GetInt32()));
        await huda.NextAsync("messagePosted");

        // Whoever was not typing has nothing to end.
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        await huda.NextAsync("messagePosted");
    }

    [Fact]
    public async Task TypingThatGoesOn_IsToldAgain_ButNotForEveryKey()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());

        for (int i = 0; i < 5; i++)
        {
            await TypeAsync(await w.KhaledAsync(), id);
        }

        Factory.Clock.Advance(TimeSpan.FromSeconds(3));
        await TypeAsync(await w.KhaledAsync(), id);
        Factory.Clock.Advance(TimeSpan.FromSeconds(7));

        // By now it is over by itself, so the message ends nothing.
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");

        int told = 0;
        while ((await huda.NextAsync()).Name == "typing")
        {
            told++;
        }

        // The first five fall within one or two seconds, however slow the machine is.
        Assert.InRange(told, 2, 4);
    }

    [Fact]
    public async Task TypingSaidAgainAtOnce_AsksTheDatabaseNothing()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        HttpClient khaled = await w.KhaledAsync();
        using QueryCounter conversations = new("ConversationsDbContext");
        using QueryCounter students = new("StudentsDbContext");

        // Only counts when both fell within the second, which a busy machine may miss.
        for (int i = 0; i < 10; i++)
        {
            long start = Stopwatch.GetTimestamp();
            await TypeAsync(khaled, id);
            Assert.True(conversations.Count > 0);
            conversations.Reset();
            students.Reset();
            await TypeAsync(khaled, id);
            if (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(1))
            {
                Assert.Equal((0, 0), (conversations.Count, students.Count));
                return;
            }

            Factory.Clock.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Fail("No two requests fell within a second.");
    }

    [Fact]
    public async Task WhoeverLosesAccessWhileTyping_IsRefusedASecondLater_AndNobodyIsLetInByAnother()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await TypeAsync(await w.KhaledAsync(), id);
        await TypeAsync(await w.MaryamAsync(), id, HttpStatusCode.NotFound);

        await TakeKhaledsAccessAsync(w);
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));

        await TypeAsync(await w.KhaledAsync(), id, HttpStatusCode.NotFound);
        await TypeAsync(await w.KhaledAsync(), id, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhenASupervisorSends_AGuardianSeesThatNobodyTypesAnyMore()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());

        await TypeAsync(await w.HudaAsync(), id);
        await WriteAsync(await w.HudaAsync(), id, "رد");

        Assert.Equal(6, ForSeconds(await khaled.NextAsync("typing")));
        Assert.Equal($$"""{"conversationId":"{{id}}","role":"Supervisor","forSeconds":0}""", (await khaled.NextAsync("typing")).Raw);
        await khaled.NextAsync("messagePosted");
    }

    [Fact]
    public async Task WhileAnotherSupervisorStillTypes_TheSignStays()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());

        await TypeAsync(await w.HudaAsync(), id);
        await TypeAsync(await w.OmarAsync(), id);
        await WriteAsync(await w.HudaAsync(), id, "رد هدى");
        await WriteAsync(await w.OmarAsync(), id, "رد عمر");

        await khaled.NextAsync("typing");
        await khaled.NextAsync("typing");
        await khaled.NextAsync("messagePosted");
        await khaled.NextAsync("statusChanged");
        Assert.Equal(0, ForSeconds(await khaled.NextAsync("typing")));
        await khaled.NextAsync("messagePosted");
    }

    [Fact]
    public async Task Typing_ChangesNothingInTheConversation()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        string before = (await ReadConversationAsync(await w.KhaledAsync(), id)).GetRawText();
        string inbox = (await BranchInboxAsync(await w.HudaAsync(), Riyadh))[0].GetRawText();

        await TypeAsync(await w.HudaAsync(), id);
        await TypeAsync(await w.HindAsync(), id);

        Assert.Equal(before, (await ReadConversationAsync(await w.KhaledAsync(), id)).GetRawText());
        Assert.Equal(inbox, (await BranchInboxAsync(await w.HudaAsync(), Riyadh))[0].GetRawText());
    }

    [Fact]
    public async Task WhoeverTakesNoPart_CannotType_NorSeeIt()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        LiveClient reem = await ConnectAsync(await w.ReemAsync());
        LiveClient huda = await ConnectAsync(await w.HudaAsync());

        foreach (HttpClient outsider in new[]
        {
            await w.ReemAsync(), await w.MaryamAsync(), await w.SaraAsync(), await w.CareTeamMemberAsync(), await w.AhmedAsync(), await w.PlatformAdministratorAsync(),
        })
        {
            await TypeAsync(outsider, id, HttpStatusCode.NotFound);
        }

        await TypeAsync(await w.KhaledAsync(), id);
        Assert.Equal(w.KhaledId, (await huda.NextAsync("typing")).Guid("userId"));
        await OpenQuestionAsync(await w.KhaledAsync(), nephew);
        await reem.NextAsync("conversationOpened");
    }
}
