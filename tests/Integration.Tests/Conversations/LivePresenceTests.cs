using System.Net;
using System.Text.Json;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Integration.Tests.Conversations;

/// <summary>Supervisors see which guardians are online and when they were last seen; nobody sees it of anyone else.</summary>
public sealed class LivePresenceTests(ApiFactory factory) : LiveTestBase(factory)
{
    private static JsonElement[] Presence(JsonElement conversation) => [.. conversation.GetProperty("presence").EnumerateArray()];

    private static async Task<JsonElement> PresenceOfAsync(HttpClient reader, Guid id, Guid userId) =>
        Presence(await ReadConversationAsync(reader, id)).Single(p => p.GetProperty("userId").GetGuid() == userId);

    [Fact]
    public async Task ASupervisor_SeesEachGuardianWithAccess_OnlineOrNot()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await ConnectAsync(await w.KhaledAsync());

        // Maryam has no access and is not in the list, although she is online.
        await ConnectAsync(await w.MaryamAsync());

        foreach (HttpClient reader in new[] { await w.HudaAsync(), await w.LaylaAsync() })
        {
            JsonElement[] seen = Presence(await ReadConversationAsync(reader, id));
            Assert.Equal(new[] { w.KhaledId, w.HindId }.Order(), seen.Select(p => p.GetProperty("userId").GetGuid()).Order());
            Assert.All(seen, p => Assert.Equal(["userId", "name", "nameEn", "isOnline", "lastSeenAt"], Properties(p)));
            JsonElement khaled = await PresenceOfAsync(reader, id, w.KhaledId);
            Assert.True(IsOnline(khaled));
            Assert.Null(LastSeenAt(khaled));
            Assert.Equal("خالد محمد علي التجريبي", Text(khaled, "name"));
            JsonElement hind = await PresenceOfAsync(reader, id, w.HindId);
            Assert.False(IsOnline(hind));
            Assert.Null(LastSeenAt(hind));
        }
    }

    [Fact]
    public async Task AGuardian_StaysOnlineForHalfAMinute_AndWasLastSeenWhenTheConnectionEnded()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        LiveClient first = await ConnectAsync(await w.KhaledAsync());
        LiveItem online = await huda.NextAsync("presence");
        Assert.Equal(["userId", "name", "nameEn", "isOnline", "lastSeenAt"], Properties(online.Data));
        Assert.Equal(w.KhaledId, online.Guid("userId"));
        Assert.True(IsOnline(online.Data));

        // A second connection changes nothing, nor does the end of one of the two.
        LiveClient second = await ConnectAsync(await w.KhaledAsync());
        await first.DisposeAsync();
        await SweepAsync();
        await second.DisposeAsync();
        DateTimeOffset ended = await SeenLastAsync(w.KhaledId);
        Assert.InRange(ended, DateTimeOffset.UtcNow.AddSeconds(-30), DateTimeOffset.UtcNow.AddSeconds(1));

        Factory.Clock.Advance(TimeSpan.FromSeconds(10));
        await SweepAsync();
        Assert.True(IsOnline(await PresenceOfAsync(await w.HudaAsync(), id, w.KhaledId)));

        Factory.Clock.Advance(TimeSpan.FromSeconds(21));
        JsonElement gone = await PresenceOfAsync(await w.HudaAsync(), id, w.KhaledId);
        Assert.False(IsOnline(gone));
        Assert.Equal(ended, LastSeenAt(gone));

        await SweepAsync();
        LiveItem offline = await huda.NextAsync("presence");
        Assert.Equal(w.KhaledId, offline.Guid("userId"));
        Assert.False(IsOnline(offline.Data));
        Assert.Equal(ended, LastSeenAt(offline.Data));
    }

    [Fact]
    public async Task AGuardianWhoComesBackWithinHalfAMinute_WasNeverAway()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        await huda.NextAsync("presence");
        await khaled.DisposeAsync();
        await SeenLastAsync(w.KhaledId);

        Factory.Clock.Advance(TimeSpan.FromSeconds(20));
        await ConnectAsync(await w.KhaledAsync());
        Factory.Clock.Advance(TimeSpan.FromSeconds(20));
        await SweepAsync();

        Assert.True(IsOnline(await PresenceOfAsync(await w.HudaAsync(), id, w.KhaledId)));
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        await huda.NextAsync("messagePosted");
    }

    [Fact]
    public async Task AGuardianWhoComesBackAfterHalfAMinute_IsTold_AlsoWhenTheirAbsenceWasNotYet()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        await huda.NextAsync("presence");
        await khaled.DisposeAsync();
        await SeenLastAsync(w.KhaledId);

        // Huda reads the conversation before the host has looked.
        Factory.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.False(IsOnline(await PresenceOfAsync(await w.HudaAsync(), id, w.KhaledId)));
        await ConnectAsync(await w.KhaledAsync());

        LiveItem back = await huda.NextAsync("presence");
        Assert.Equal((w.KhaledId, true), (back.Guid("userId"), IsOnline(back.Data)));

        // The absence is over, and is not told any more.
        await SweepAsync();
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        await huda.NextAsync("messagePosted");
    }

    [Fact]
    public async Task TheFirstEvent_AndWhatFollows_DoNotWaitForTheOthersToBeTold()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int asked = 0;
        StudentsTrouble trouble = new();
        using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        await using LiveClient huda = await LiveClient.ConnectAsync(On(host, await w.HudaAsync()));
        await UntilAnnouncedAsync(host.Services);

        // The first question about Khaled is whom to tell that he is online.
        trouble.WhenAskedAbout = _ => Interlocked.Increment(ref asked) == 1 ? answer.Task : Task.CompletedTask;
        try
        {
            await using LiveClient khaled = await LiveClient.ConnectAsync(On(host, await w.KhaledAsync()));
            await WriteAsync(On(host, await w.HudaAsync()), id, "رد");
            await khaled.NextAsync("messagePosted");
            await huda.NextAsync("messagePosted");
            await huda.NextAsync("statusChanged");

            answer.SetResult();
            Assert.Equal(w.KhaledId, (await huda.NextAsync("presence")).Guid("userId"));
        }
        finally
        {
            answer.TrySetResult();
        }
    }

    [Fact]
    public async Task LastSeen_IsWrittenWhileTheConnectionIsOpen_AndSurvivesARestart()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await ConnectAsync(await w.KhaledAsync());
        Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        DateTimeOffset before = Factory.Clock.GetUtcNow();
        await SweepAsync();

        // A host that starts now knows of no connection: the one before it stopped without a word.
        using WebApplicationFactory<Program> restarted = Factory.WithWebHostBuilder(_ => { });
        JsonElement khaled = await PresenceOfAsync(On(restarted, await w.HudaAsync()), id, w.KhaledId);
        Assert.False(IsOnline(khaled));
        Assert.InRange(LastSeenAt(khaled)!.Value, before.AddMilliseconds(-1), Factory.Clock.GetUtcNow());
    }

    [Fact]
    public async Task ChangesOfPresence_ReachOnlyThoseWhoMaySeeThem()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        LiveClient reem = await ConnectAsync(await w.ReemAsync());
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        LiveClient layla = await ConnectAsync(await w.LaylaAsync());

        LiveClient hind = await ConnectAsync(await w.HindAsync());
        Assert.Equal(w.HindId, (await huda.NextAsync("presence")).Guid("userId"));
        Assert.Equal(w.HindId, (await layla.NextAsync("presence")).Guid("userId"));

        // Neither guardian hears of a Supervisor, nor of the other guardian; Huda does not hear of Layla.
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await khaled.NextAsync("messagePosted");
        await hind.NextAsync("messagePosted");
        await huda.NextAsync("messagePosted");

        // Khaled has no conversation in Jeddah yet: his coming online was nothing to Reem.
        await OpenQuestionAsync(await w.KhaledAsync(), nephew);
        await reem.NextAsync("conversationOpened");
        await khaled.DisposeAsync();
        await SeenLastAsync(w.KhaledId);
        Factory.Clock.Advance(TimeSpan.FromSeconds(31));
        await SweepAsync();
        Assert.Equal(w.KhaledId, (await reem.NextAsync("presence")).Guid("userId"));
    }

    [Fact]
    public async Task AGuardianWhoLosesAccess_IsSeenNoMore()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await TakeKhaledsAccessAsync(w);
        LiveClient huda = await ConnectAsync(await w.HudaAsync());

        await ConnectAsync(await w.KhaledAsync());
        await ConnectAsync(await w.HindAsync());

        Assert.Equal(w.HindId, (await huda.NextAsync("presence")).Guid("userId"));
        Assert.Equal([w.HindId], Presence(await ReadConversationAsync(await w.HudaAsync(), id)).Select(p => p.GetProperty("userId").GetGuid()));
    }

    [Fact]
    public async Task ThePresenceOfStaff_IsNotEvenWrittenDown()
    {
        using ConversationWorld w = await WorldAsync();
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        await ConnectAsync(await w.HudaAsync());
        LiveClient layla = await ConnectAsync(await w.LaylaAsync());
        await layla.DisposeAsync();
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await SweepAsync();
        await khaled.DisposeAsync();

        await SeenLastAsync(w.KhaledId);
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from conversations.last_seen"));
    }

    [Fact]
    public async Task Presence_ChangesNothingInTheConversation()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        string before = (await ReadConversationAsync(await w.HindAsync(), id)).GetRawText();
        string inbox = (await BranchInboxAsync(await w.HudaAsync(), Riyadh))[0].GetRawText();

        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        await ConnectAsync(await w.HudaAsync());
        await AssertUnchangedAsync();

        Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await SweepAsync();
        await SeenLastAsync(w.KhaledId);
        await AssertUnchangedAsync();

        await khaled.DisposeAsync();
        await WaitUntilOfflineAsync(Factory.Services, w.KhaledId);
        await AssertUnchangedAsync();

        // The status and the time of the last message are in the inbox.
        async Task AssertUnchangedAsync()
        {
            Assert.Equal(before, (await ReadConversationAsync(await w.HindAsync(), id)).GetRawText());
            Assert.Equal(inbox, (await BranchInboxAsync(await w.HudaAsync(), Riyadh))[0].GetRawText());
        }

        // The server notices the end of a connection a little later.
        async Task WaitUntilOfflineAsync(IServiceProvider host, Guid userId)
        {
            for (int i = 0; i < 100; i++)
            {
                Factory.Clock.Advance(TimeSpan.FromSeconds(31));
                await SweepAsync(host);
                if (!IsOnline(await PresenceOfAsync(await w.HudaAsync(), id, userId)))
                {
                    return;
                }

                await Task.Delay(50);
            }

            throw new TimeoutException("The guardian stayed online.");
        }
    }

    [Fact]
    public async Task ComingOnlineThatCouldNotBeTold_IsToldWhenTheyConnectAgain_OrALittleLater()
    {
        using ConversationWorld w = await WorldAsync();
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        StudentsTrouble trouble = new();
        using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        await using LiveClient huda = await LiveClient.ConnectAsync(On(host, await w.HudaAsync()));
        await UntilAnnouncedAsync(host.Services);

        Dictionary<Guid, TaskCompletionSource> failed = new[] { w.KhaledId, w.HindId }
            .ToDictionary(u => u, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        trouble.WhenAskedAbout = userId =>
        {
            failed[userId].TrySetResult();
            throw new InvalidOperationException("The database is away.");
        };
        await ConnectAnyhowAsync(On(host, await w.KhaledAsync()));
        await ConnectAnyhowAsync(On(host, await w.HindAsync()));
        await Task.WhenAll(failed.Values.Select(f => f.Task)).WaitAsync(TimeSpan.FromSeconds(20));
        trouble.WhenAskedAbout = _ => Task.CompletedTask;

        await using LiveClient khaled = await LiveClient.ConnectAsync(On(host, await w.KhaledAsync()));
        LiveItem told = await huda.NextAsync("presence");
        Assert.Equal((w.KhaledId, true), (told.Guid("userId"), IsOnline(told.Data)));

        // Hind does not connect again, and by the rule is online for half a minute still.
        await UntilAnnouncedAsync(host.Services, w.KhaledId);
        await SweepAsync(host.Services);
        told = await huda.NextAsync("presence");
        Assert.Equal((w.HindId, true), (told.Guid("userId"), IsOnline(told.Data)));
    }

    /// <summary>Opens a connection and gives it up, whether or not the server managed to answer.</summary>
    private static async Task ConnectAnyhowAsync(HttpClient client)
    {
        try
        {
            await using LiveClient live = await LiveClient.ConnectAsync(client);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or System.Threading.Channels.ChannelClosedException
            or Xunit.Sdk.XunitException)
        {
            // The server failed.
        }
    }

    [Fact]
    public async Task ComingOnline_IsToldAlsoWhenTheClientIsGoneBeforeItsFirstEvent()
    {
        using ConversationWorld w = await WorldAsync();
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StudentsTrouble trouble = new();
        using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        await using LiveClient huda = await LiveClient.ConnectAsync(On(host, await w.HudaAsync()));
        await UntilAnnouncedAsync(host.Services);
        HttpClient khaled = On(host, await w.KhaledAsync());

        trouble.WhenAskedAbout = _ =>
        {
            asked.TrySetResult();
            return answer.Task;
        };
        using CancellationTokenSource givesUp = new();
        Task<HttpResponseMessage> connecting = khaled.GetAsync(TestApi.Url(LiveClient.Url), HttpCompletionOption.ResponseHeadersRead, givesUp.Token);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await givesUp.CancelAsync();
        answer.SetResult();
        try
        {
            (await connecting.WaitAsync(TimeSpan.FromSeconds(20))).Dispose();
        }
        catch (OperationCanceledException)
        {
            // Given up before the headers came.
        }

        Assert.Equal(w.KhaledId, (await huda.NextAsync("presence")).Guid("userId"));
    }

    [Fact]
    public async Task GoingOfflineThatCouldNotBeWritten_IsWrittenAndToldLater_AndHoldsUpNobodyElse()
    {
        using ConversationWorld w = await WorldAsync();
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        StudentsTrouble trouble = new();
        using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        await using LiveClient huda = await LiveClient.ConnectAsync(On(host, await w.HudaAsync()));
        await UntilAnnouncedAsync(host.Services);
        LiveClient khaled = await LiveClient.ConnectAsync(On(host, await w.KhaledAsync()));
        LiveClient hind = await LiveClient.ConnectAsync(On(host, await w.HindAsync()));
        await huda.NextAsync("presence");
        await huda.NextAsync("presence");

        TaskCompletionSource failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        trouble.WhenAskedAbout = userId =>
        {
            if (userId != w.KhaledId)
            {
                return Task.CompletedTask;
            }

            failed.TrySetResult();
            throw new InvalidOperationException("The database is away.");
        };
        DateTimeOffset left = Factory.Clock.GetUtcNow();
        await khaled.DisposeAsync();
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await hind.DisposeAsync();
        await SeenLastAsync(w.HindId);
        Factory.Clock.Advance(TimeSpan.FromSeconds(31));
        await SweepAsync(host.Services);

        LiveItem offline = await huda.NextAsync("presence");
        Assert.Equal((w.HindId, false), (offline.Guid("userId"), IsOnline(offline.Data)));

        Factory.Clock.Advance(TimeSpan.FromSeconds(5));
        trouble.WhenAskedAbout = _ => Task.CompletedTask;
        await SweepAsync(host.Services);
        offline = await huda.NextAsync("presence");
        Assert.Equal((w.KhaledId, false), (offline.Guid("userId"), IsOnline(offline.Data)));
        Assert.InRange(LastSeenAt(offline.Data)!.Value, left.AddMilliseconds(-1), left.AddSeconds(20));

        // Each is told once.
        await SweepAsync(host.Services);
        await using LiveClient back = await LiveClient.ConnectAsync(On(host, await w.HindAsync()));
        offline = await huda.NextAsync("presence");
        Assert.Equal((w.HindId, true), (offline.Guid("userId"), IsOnline(offline.Data)));
    }

    [Fact]
    public async Task LastSeen_IsWrittenAlsoBeforeThereIsAConversation()
    {
        using ConversationWorld w = await WorldAsync();
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        await khaled.DisposeAsync();
        DateTimeOffset at = await SeenLastAsync(w.KhaledId);

        Guid id = Id(await OpenQuestionAsync(await w.HindAsync(), w.Student));
        Factory.Clock.Advance(TimeSpan.FromSeconds(31));

        Assert.Equal(at, LastSeenAt(await PresenceOfAsync(await w.HudaAsync(), id, w.KhaledId)));
    }

    [Fact]
    public async Task LastSeen_IsWrittenOfSomeoneWhoBecomesAGuardianWhileConnected()
    {
        using ConversationWorld w = await WorldAsync();
        Guid sara = await Factory.UserIdAsync(ApiFactory.Sara);
        await ConnectAsync(await w.SaraAsync());
        Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await SweepAsync();
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from conversations.last_seen"));

        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.OtherStudent, new { userId = sara, link = new { relation = "Aunt", hasAccess = true } });
        Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await SweepAsync();

        Assert.Equal(sara, await Factory.ScalarAsync<Guid>("select \"UserId\" from conversations.last_seen"));
    }

    [Fact]
    public async Task ComingOnline_CostsTheSame_HoweverManyConversationsThereAre()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid jeddahs = Id(await OpenQuestionAsync(await w.KhaledAsync(), await w.AddKhaledsNephewInJeddahAsync()));
        await AssignAsync(ahmed, w.OmarId, await Factory.RoleIdAsync(ConversationWorld.Supervisor), Jeddah);

        int one = await QueriesAsync(questions: 1);
        Factory.Clock.Advance(TimeSpan.FromSeconds(31));
        await SweepAsync();
        int five = await QueriesAsync(questions: 4);

        Assert.Equal(one, five);

        // Hind comes online. Omar is handed it, and may not see it while Riyadh is closed; then he hears of Jeddah.
        async Task<int> QueriesAsync(int questions)
        {
            for (int i = 0; i < questions; i++)
            {
                await OpenQuestionAsync(await w.HindAsync(), w.Student);
            }

            await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);
            LiveClient omar = await ConnectAsync(On(Factory, await w.OmarAsync()));
            int count;
            LiveClient hind;
            using (QueryCounter queries = new("ConversationsDbContext"))
            {
                hind = await ConnectAsync(await w.HindAsync());
                await WriteAsync(await w.KhaledAsync(), jeddahs, "سؤال");
                await omar.NextAsync("messagePosted");
                count = queries.Count;
            }

            await omar.DisposeAsync();
            await hind.DisposeAsync();
            await SeenLastAsync(w.HindId);
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/activate", null, HttpStatusCode.OK);
            return count;
        }
    }
}
