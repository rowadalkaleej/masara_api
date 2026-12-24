using System.Net;
using System.Text.Json;
using Identity.Contracts.Users;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Conversations;

/// <summary>Which changes of a conversation reach whom, live. An event says what changed, never the text.</summary>
public sealed class LiveMessageTests(ApiFactory factory) : LiveTestBase(factory)
{
    [Fact]
    public async Task AMessage_ReachesEveryoneWhoTakesPart_WithoutItsText()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, "عنوان سري"));
        LiveClient[] all =
        [
            await ConnectAsync(await w.HudaAsync()), await ConnectAsync(await w.OmarAsync()), await ConnectAsync(await w.LaylaAsync()),
            await ConnectAsync(await w.KhaledAsync()), await ConnectAsync(await w.HindAsync()),
        ];

        Guid message = Id(await WriteAsync(await w.HindAsync(), id, "نص سري"));

        DateTimeOffset at = (await ReadMessageAsync(await w.HudaAsync(), id, message)).GetProperty("sentAt").GetDateTimeOffset();
        foreach (LiveClient live in all)
        {
            LiveItem posted = await live.SkipToAsync("messagePosted");
            Assert.Equal(["conversationId", "messageId", "lastMessageAt"], posted.Data.EnumerateObject().Select(p => p.Name));
            Assert.Equal(id, posted.Guid("conversationId"));
            Assert.Equal(message, posted.Guid("messageId"));
            Assert.Equal(at, posted.Data.GetProperty("lastMessageAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
            Assert.DoesNotContain("سري", posted.Raw, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ASupervisorsInbox_LearnsOfANewConversation_AMessage_AndTheStatus()
    {
        using ConversationWorld w = await WorldAsync();
        LiveClient[] supervisors = [await ConnectAsync(await w.HudaAsync()), await ConnectAsync(await w.OmarAsync()), await ConnectAsync(await w.LaylaAsync())];

        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        foreach (LiveClient live in supervisors)
        {
            LiveItem opened = await live.NextAsync("conversationOpened");
            Assert.Equal(["conversationId", "messageId", "status", "lastMessageAt"], opened.Data.EnumerateObject().Select(p => p.Name));
            Assert.Equal(id, opened.Guid("conversationId"));
            Assert.Equal(Id(Messages(question)[0]), opened.Guid("messageId"));
            Assert.Equal("WaitingForSupervisor", Text(opened.Data, "status"));
        }

        // The status stays the same when a guardian adds something, and changes with an answer.
        await WriteAsync(await w.KhaledAsync(), id, "إضافة");
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await WriteAsync(await w.HindAsync(), id, "سؤال");
        foreach (LiveClient live in supervisors)
        {
            await live.NextAsync("messagePosted");
            await live.NextAsync("messagePosted");
            LiveItem answered = await live.NextAsync("statusChanged");
            Assert.Equal(["conversationId", "status", "lastMessageAt"], answered.Data.EnumerateObject().Select(p => p.Name));
            Assert.Equal(id, answered.Guid("conversationId"));
            Assert.Equal("WaitingForGuardian", Text(answered.Data, "status"));
            await live.NextAsync("messagePosted");
            Assert.Equal("WaitingForSupervisor", Text((await live.NextAsync("statusChanged")).Data, "status"));
        }
    }

    [Fact]
    public async Task AnEdit_ADelete_AndAHide_AreTold_AndAnEditThatChangesNothingIsNot()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid first = Id(await WriteAsync(await w.KhaledAsync(), id, "نص"));
        Guid second = Id(await WriteAsync(await w.KhaledAsync(), id, "نص آخر"));
        LiveClient hind = await ConnectAsync(await w.HindAsync());
        LiveClient omar = await ConnectAsync(await w.OmarAsync());

        await EditAsync(await w.KhaledAsync(), id, first, "نص");
        await EditAsync(await w.KhaledAsync(), id, first, "نص جديد سري");
        await DeleteAsync(await w.KhaledAsync(), id, first);
        await HideAsync(await w.HudaAsync(), id, second);

        foreach (LiveClient live in new[] { hind, omar })
        {
            foreach ((Guid message, string change) in new[] { (first, "Edited"), (first, "Deleted"), (second, "Hidden") })
            {
                LiveItem changed = await live.NextAsync("messageChanged");
                Assert.Equal(["conversationId", "messageId", "change"], changed.Data.EnumerateObject().Select(p => p.Name));
                Assert.Equal((id, message, change), (changed.Guid("conversationId"), changed.Guid("messageId"), Text(changed.Data, "change")));
            }
        }
    }

    [Fact]
    public async Task WhatWasWrittenWhileAGuardianWasAway_IsThereOnceWhenTheyReadAgain()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        await khaled.DisposeAsync();
        Guid away = Id(await WriteAsync(await w.HudaAsync(), id, "أثناء الغياب"));

        LiveClient again = await ConnectAsync(await w.KhaledAsync());
        Guid between = Id(await WriteAsync(await w.HudaAsync(), id, "بين الاتصال والقراءة"));
        Guid[] read = [.. Messages(await ReadConversationAsync(await w.KhaledAsync(), id)).Select(Id)];

        Assert.Single(read, away);
        Assert.Single(read, between);
        Assert.Equal(between, (await again.NextAsync("messagePosted")).Guid("messageId"));
    }

    [Fact]
    public async Task WhileMessagesKeepComing_ConnectingAndThenReading_MissesNone()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        List<Guid> written = [];
        TaskCompletionSource some = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var writing = Task.Run(async () =>
        {
            for (int i = 0; i < 20; i++)
            {
                written.Add(Id(await WriteAsync(huda, id, $"رد {i}")));
                if (i == 3)
                {
                    some.SetResult();
                }
            }
        });

        await some.Task.WaitAsync(TimeSpan.FromSeconds(20));
        LiveClient live = await ConnectAsync(khaled);
        List<Guid> known = [.. Messages(await ReadConversationAsync(khaled, id)).Select(Id)];
        await writing;

        // What the read did not have yet is told; what is told may be known already.
        Assert.Equal(known.Count, known.Distinct().Count());
        while (!known.Contains(written[^1]))
        {
            known.Add((await live.SkipToAsync("messagePosted")).Guid("messageId"));
        }

        Assert.Empty(written.Except(known));
    }

    [Fact]
    public async Task TheHeadSupervisor_FollowsASecondBranchToo()
    {
        using ConversationWorld w = await WorldAsync();
        Guid riyadhs = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid jeddahs = Id(await OpenQuestionAsync(await w.KhaledAsync(), await w.AddKhaledsNephewInJeddahAsync()));
        Guid answer = Id(await WriteAsync(await w.ReemAsync(), jeddahs, "رد"));
        LiveClient layla = await ConnectAsync(await w.LaylaAsync());

        // Only Khaled is a guardian in Jeddah, and in both branches: told once for each child.
        await ConnectAsync(await w.KhaledAsync());
        Assert.Equal(w.KhaledId, (await layla.NextAsync("presence")).Guid("userId"));
        Assert.Equal(w.KhaledId, (await layla.NextAsync("presence")).Guid("userId"));

        await TypeAsync(await w.KhaledAsync(), jeddahs);
        LiveItem typing = await layla.NextAsync("typing");
        Assert.Equal((jeddahs, w.KhaledId), (typing.Guid("conversationId"), typing.Guid("userId")));

        await ReadUpToAsync(await w.KhaledAsync(), jeddahs, answer);
        LiveItem read = await layla.NextAsync("messagesRead");
        Assert.Equal((jeddahs, answer, w.KhaledId), (read.Guid("conversationId"), read.Guid("messageId"), read.Guid("userId")));

        Guid question = Id(await WriteAsync(await w.KhaledAsync(), jeddahs, "سؤال"));
        await layla.NextAsync("typing");
        Assert.Equal(question, (await layla.NextAsync("messagePosted")).Guid("messageId"));
        Assert.Equal(jeddahs, (await layla.NextAsync("statusChanged")).Guid("conversationId"));
        await WriteAsync(await w.HindAsync(), riyadhs, "سؤال");
        Assert.Equal(riyadhs, (await layla.NextAsync("messagePosted")).Guid("conversationId"));
    }

    [Fact]
    public async Task WhoeverTakesNoPart_ReceivesNothing()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        // A Supervisor, the Branch Manager and the Academic Coordinator of the other branch.
        LiveClient[] jeddah =
        [
            await ConnectAsync(await w.ReemAsync()), await ConnectAsync(await w.ManalAsync()), await ConnectAsync(await w.YaraAsync()),
        ];
        LiveClient maryam = await ConnectAsync(await w.MaryamAsync());
        LiveClient[] staff = [await ConnectAsync(await w.CareTeamMemberAsync()), await ConnectAsync(await w.PlatformAdministratorAsync())];

        // Everything there is to tell happens in a conversation they take no part in.
        Guid salems = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid message = Id(await WriteAsync(await w.KhaledAsync(), salems, "سؤال"));
        await WriteAsync(await w.HudaAsync(), salems, "رد");
        await EditAsync(await w.KhaledAsync(), salems, message, "تعديل");
        await HideAsync(await w.HudaAsync(), salems, message);
        await huda.SkipToAsync("messageChanged");
        await huda.SkipToAsync("messageChanged");

        // Then each of them does take part in one, and that is the first they hear.
        Guid jeddahs = Id(await OpenQuestionAsync(await w.KhaledAsync(), nephew));
        foreach (LiveClient live in jeddah)
        {
            Assert.Equal(jeddahs, (await live.NextAsync("conversationOpened")).Guid("conversationId"));
        }

        foreach (string email in new[] { "care-team-member@masara.test", ApiFactory.AdminEmail })
        {
            await FamilyTests.AddGuardianAsync(ahmed, w.OtherStudent,
                new { userId = await Factory.UserIdAsync(email), link = new { relation = "Uncle", hasAccess = true } });
        }

        Guid others = Id(await OpenQuestionAsync(await w.MaryamAsync(), w.OtherStudent));
        foreach (LiveClient live in staff.Append(maryam))
        {
            Assert.Equal(others, (await live.NextAsync("conversationOpened")).Guid("conversationId"));
        }
    }

    [Fact]
    public async Task AGuardianWhoLosesAccessWhileConnected_HearsNoMoreOfIt()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await khaled.NextAsync("messagePosted");
        await khaled.NextAsync("statusChanged");

        await TakeKhaledsAccessAsync(w);
        await WriteAsync(await w.HindAsync(), id, "بعد السحب");
        Guid other = Id(await OpenQuestionAsync(await w.MaryamAsync(), w.OtherStudent));

        Assert.Equal(other, (await khaled.NextAsync("conversationOpened")).Guid("conversationId"));
    }

    [Fact]
    public async Task ASupervisorWhoLosesTheRoleWhileConnected_HearsNoMoreOfTheBranch()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        await AssignAsync(ahmed, w.OmarId, await Factory.RoleIdAsync(ConversationWorld.Supervisor), Jeddah);
        LiveClient omar = await ConnectAsync(await w.OmarAsync());
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        await omar.NextAsync("messagePosted");

        Guid riyadhs = await Factory.ScalarAsync<Guid>(
            "select \"Id\" from identity.user_role_assignments where \"UserId\" = @user and \"ScopeId\" = @branch", ("user", w.OmarId), ("branch", Riyadh));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"/api/v1/identity/users/{w.OmarId}/access/{riyadhs}", null, HttpStatusCode.NoContent);
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        await huda.NextAsync("messagePosted");
        await huda.NextAsync("messagePosted");
        Guid jeddahs = Id(await OpenQuestionAsync(await w.KhaledAsync(), nephew));

        Assert.Equal(jeddahs, (await omar.NextAsync("conversationOpened")).Guid("conversationId"));
    }

    [Fact]
    public async Task ASupervisorOfABranchThatIsClosed_HearsNothingOfIt()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid riyadhs = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid jeddahs = Id(await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync()));
        Guid answer = Id(await WriteAsync(await w.HudaAsync(), riyadhs, "رد"));
        await AssignAsync(ahmed, w.OmarId, await Factory.RoleIdAsync(ConversationWorld.Supervisor), Jeddah);
        LiveClient omar = await ConnectAsync(await w.OmarAsync());

        // A guardian writes nothing in a closed branch, but still types and reads.
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);
        await TypeAsync(khaled, riyadhs);
        await ReadUpToAsync(khaled, riyadhs, answer);

        // Omar is a Supervisor in both branches: Jeddah's message is the next he hears of.
        Guid jeddahsMessage = Id(await WriteAsync(khaled, jeddahs, "سؤال"));
        Assert.Equal(jeddahsMessage, (await omar.NextAsync("messagePosted")).Guid("messageId"));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/activate", null, HttpStatusCode.OK);
        Guid after = Id(await WriteAsync(await w.HindAsync(), riyadhs, "بعد الفتح"));
        Assert.Equal(after, (await omar.NextAsync("messagePosted")).Guid("messageId"));
    }

    [Fact]
    public async Task WhenItIsNotKnownWhomToTell_EveryConnectionEnds_SoThatClientsReadAgain()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid answer = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        StudentsTrouble trouble = new();
        using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        HttpClient huda = On(host, await w.HudaAsync());
        HttpClient khaled = On(host, await w.KhaledAsync());
        Guid posted = Guid.Empty;

        // Each of them succeeds: what it did is saved.
        Func<Task>[] changes =
        [
            async () => posted = Id(await WriteAsync(khaled, id, "سؤال")),
            () => EditAsync(khaled, id, posted, "سؤال آخر"),
            () => ReadUpToAsync(khaled, id, answer),
            () => OpenQuestionAsync(khaled, w.Student),
        ];
        foreach (Func<Task> change in changes)
        {
            await using LiveClient live = await LiveClient.ConnectAsync(huda);
            trouble.WhenAskedWhoSees = _ => throw new InvalidOperationException("The database is away.");
            await change();
            trouble.WhenAskedWhoSees = _ => Task.CompletedTask;

            // Nothing says that it may not be opened again.
            Assert.Empty(await live.EndAsync());
            Assert.False(live.WasCut);
        }

        await using LiveClient again = await LiveClient.ConnectAsync(huda);
        Assert.Equal("سؤال آخر", Text(await ReadMessageAsync(huda, id, posted), "text"));
        Guid next = Id(await WriteAsync(khaled, id, "شكرا"));
        Assert.Equal(next, (await again.NextAsync("messagePosted")).Guid("messageId"));
    }

    [Fact]
    public async Task ATypingEventThatIsLost_EndsNoConnection()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        bool asked = false;
        StudentsTrouble trouble = new();
        using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        await using LiveClient khaled = await LiveClient.ConnectAsync(On(host, await w.KhaledAsync()));
        await UntilAnnouncedAsync(host.Services);

        trouble.WhenAskedWhoSees = _ =>
        {
            asked = true;
            throw new InvalidOperationException("The database is away.");
        };
        await TypeAsync(On(host, await w.HudaAsync()), id);
        Assert.True(asked);
        trouble.WhenAskedWhoSees = _ => Task.CompletedTask;

        await WriteAsync(On(host, await w.OmarAsync()), id, "رد");
        await khaled.NextAsync("messagePosted");
    }

    [Fact]
    public async Task AChangeThatIsRolledBack_IsNeverTold()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        bool namesFail = false;
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            ServiceDescriptor real = services.Last(d => d.ServiceType == typeof(IUserDirectory));
            services.AddScoped(sp => AbandonedFilesTests.FailingDirectory.Over(
                (IUserDirectory)ActivatorUtilities.CreateInstance(sp, real.ImplementationType!), () => namesFail));
        }));
        using HttpClient khaled = host.CreateClient();
        khaled.DefaultRequestHeaders.Authorization = (await w.KhaledAsync()).DefaultRequestHeaders.Authorization;
        await using LiveClient live = await LiveClient.ConnectAsync(khaled);

        // The names are read last, when the message is saved and only the commit is missing.
        namesFail = true;
        await WriteAsync(khaled, id, "لن يحفظ", HttpStatusCode.InternalServerError);
        namesFail = false;
        Guid kept = Id(await WriteAsync(khaled, id, "محفوظ"));

        Assert.Equal(kept, (await live.NextAsync("messagePosted")).Guid("messageId"));
    }
}
