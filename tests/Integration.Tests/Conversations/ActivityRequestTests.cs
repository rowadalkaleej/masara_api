using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>A Supervisor asks the guardians to do activities at home, by the family role of the Active IEP.</summary>
public sealed class ActivityRequestTests(ApiFactory factory) : ActivityRequestTestBase(factory)
{
    [Fact]
    public async Task ASupervisor_SendsWhatTheFamilyRoleHasAndASuggestedActivity_AndEveryGuardianWithAccessSeesIt()
    {
        (SectionWorld w, JsonElement iep) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement offer = await ReadAsync(TryOfferAsync(w.Huda, w.Student));
        (JsonElement looks, JsonElement says) = (Offered(offer, "LOOKS"), Offered(offer, "SAYS"));
        Assert.Equal((true, "Look at him"), (Is(looks, "isSuggested"), Text(looks.GetProperty("instruction"), "en")));
        Assert.Equal((false, "Name things at dinner"), (Is(says, "isSuggested"), Text(says.GetProperty("instruction"), "en")));
        Assert.Equal((Id(iep), InDays(0)), (offer.GetProperty("iepId").GetGuid(), Text(offer, "today")));

        // One as it is offered, for today; one in the Supervisor's own words, without a date.
        JsonElement opened = await ReadAsync(TryOpenAsync(w.Huda, w.Student,
        [
            new { sourceId = SourceOf(says), dueOn = InDays(0) }, new { sourceId = SourceOf(looks), instruction = new { ar = " انظروا إليه خمس مرات ", en = " " } },
        ]), HttpStatusCode.Created);

        // A later edit of the IEP does not change what was sent.
        await ReadAsync(TryPutAsync(w.Huda, iep, $"family-role/practices/{SourceOf(says)}", new { instruction = new { en = "Something else" } }));
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync();
        foreach (HttpClient guardian in new[] { father, aunt })
        {
            JsonElement read = await ReadRequestAsync(guardian, Id(opened));
            Assert.Equal(("ActivityRequest", "WaitingForGuardian", "أنشطة الأسبوع"), (Text(read, "kind"), Text(read, "status"), Text(read, "title")));
            Assert.Empty(read.GetProperty("messages").EnumerateArray());
            JsonElement[] activities = Activities(read);
            Assert.Equal(
                [(("مدخل SAYS", "Entry SAYS"), ("سموا الأشياء على العشاء", "Name things at dinner"), InDays(0)), (("مدخل LOOKS", "Entry LOOKS"), ("انظروا إليه خمس مرات", null), null)],
                activities.Select(a => (Both(a.GetProperty("objective")), Both(a.GetProperty("instruction")), Text(a, "dueOn"))));
            Assert.Equal(says.GetProperty("objectiveId").GetGuid(), activities[0].GetProperty("objectiveId").GetGuid());
            Assert.All(activities, a => Assert.Equal(JsonValueKind.Null, a.GetProperty("done").ValueKind));
            Assert.True(Is(read.GetProperty("activityRequest"), "canMark"));
        }

        using HttpClient mother = await MotherAsync();
        await SendAsync(mother, HttpMethod.Get, $"{Conversations}/{Id(opened)}", null, HttpStatusCode.NotFound);

        JsonElement inInbox = Assert.Single(await ItemsAsync(w.Huda, $"{Conversations}/branches/{Riyadh}/inbox"));
        Assert.Equal((Id(opened), "ActivityRequest", "WaitingForGuardian"), (Id(inInbox), Text(inInbox, "kind"), Text(inInbox, "status")));

        // The Head Supervisor sends one for a student of any branch.
        await ReadAsync(TryOpenAsync(w.Layla, w.Student, [new { sourceId = SourceOf(looks) }]), HttpStatusCode.Created);
    }

    [Fact]
    public async Task ARequest_NeedsAnActivityThatIsOffered_ATitle_AndADateFromToday()
    {
        (SectionWorld w, JsonElement iep) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement offer = await ReadAsync(TryOfferAsync(w.Huda, w.Student));
        Guid looks = SourceOf(Offered(offer, "LOOKS"));

        await AssertInvalidAsync(TryOpenAsync(w.Huda, w.Student, []), "activities");
        await AssertInvalidAsync(TryOpenAsync(w.Huda, w.Student, [new { sourceId = looks }, new { sourceId = looks }]), "activities");
        await AssertInvalidAsync(TryOpenAsync(w.Huda, w.Student, [.. Enumerable.Range(0, 21).Select(_ => new { sourceId = Guid.CreateVersion7() })]), "activities");
        await AssertInvalidAsync(TryOpenAsync(w.Huda, w.Student, [new { }], title: " "), "title", "activities[0].sourceId");
        await AssertInvalidAsync(TryOpenAsync(w.Huda, w.Student, [new { sourceId = looks, instruction = new { ar = " " } }]), "activities[0].instruction");
        await AssertInvalidAsync(TryOpenAsync(w.Huda, w.Student, [new { sourceId = looks, dueOn = InDays(-1) }]), "activities[0].dueOn");

        // Stopped while the form was open.
        await ReadAsync(TryStopAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.not_offered", TryOpenAsync(w.Huda, w.Student, [new { sourceId = looks }]));
        Assert.Empty(await ItemsAsync(w.Huda, $"{Conversations}/branches/{Riyadh}/inbox"));
    }

    [Fact]
    public async Task WithoutAnActiveIep_OrWithNothingToSend_ItIsRefused()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ObjectiveAsync(w, "SAYS", await GoalAsync(w), [w.Entries.Words]);
        object[] any = [new { sourceId = Guid.CreateVersion7() }];
        JsonElement draft = await DraftAsync(w);
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.no_active_iep", TryOfferAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.no_active_iep", TryOpenAsync(w.Huda, w.Student, any));

        await ActivateAsync(w, draft);
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.nothing_to_send", TryOfferAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.nothing_to_send", TryOpenAsync(w.Huda, w.Student, any));
    }

    [Fact]
    public async Task WhileTheStudentIsSuspended_NoneIsOpened()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        object[] looks = [new { sourceId = SourceOf(Offered(await ReadAsync(TryOfferAsync(w.Huda, w.Student)), "LOOKS")) }];
        await Suspending.SuspendAsync(w.Ahmed, w.Student);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "conversations.conversations.student_suspended", TryOfferAsync(w.Huda, w.Student));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "conversations.conversations.student_suspended", TryOpenAsync(w.Huda, w.Student, looks));

        await Suspending.LiftAsync(w.Ahmed, w.Student);
        await ReadAsync(TryOpenAsync(w.Huda, w.Student, looks), HttpStatusCode.Created);
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranchAndTheHeadSupervisor_OpenOne()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        using HttpClient father = await FatherAsync();
        using HttpClient mother = await MotherAsync();
        using HttpClient sara = await SaraAsync();
        object[] looks = [new { sourceId = SourceOf(Offered(await ReadAsync(TryOfferAsync(w.Huda, w.Student)), "LOOKS")) }];

        foreach (HttpClient other in new[] { father, w.Mohamed, sara, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, $"{Codes}.opening_not_allowed", TryOfferAsync(other, w.Student));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, $"{Codes}.opening_not_allowed", TryOpenAsync(other, w.Student, looks));
        }

        // Omar is a Supervisor of another branch.
        foreach (HttpClient outsider in new[] { w.Omar, mother })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.student_not_found", TryOfferAsync(outsider, w.Student));
            await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.student_not_found", TryOpenAsync(outsider, w.Student, looks));
        }
    }

    [Fact]
    public async Task EachGuardianWithAccess_IsToldOnce_WithALinkOnlyOutsideTheApp_AndNeverReminded()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement offer = await ReadAsync(TryOfferAsync(w.Huda, w.Student));
        Guid id = Id(await ReadAsync(
            TryOpenAsync(w.Huda, w.Student, [new { sourceId = SourceOf(Offered(offer, "LOOKS")), dueOn = InDays(2) }], "نص سري", "عنوان سري"), HttpStatusCode.Created));
        await DrainOutboxAsync();

        using (HttpClient father = await FatherAsync())
        using (HttpClient aunt = await AuntAsync())
        using (HttpClient mother = await MotherAsync())
        {
            foreach (HttpClient guardian in new[] { father, aunt })
            {
                Assert.Equal($"/conversations/{id}", Text(Assert.Single(await ToldAsync(guardian, Asked)), "link"));
                Assert.Empty(await ToldAsync(guardian, "conversations.message_posted"));
            }

            Assert.Empty(await ToldAsync(mother, Asked));
        }

        string[] outside = Outside(id);
        Assert.Equal(2, outside.Length);
        Assert.All(outside, l => Assert.DoesNotContain("سري", l, StringComparison.Ordinal));
        Assert.All(outside, l => Assert.DoesNotContain("Look at him", l, StringComparison.Ordinal));

        // Past the date of the activity, with nothing done.
        MoveTo(days: 5, hour: 10);
        await RunJobAsync("conversations.branch-inbox");
        Assert.Equal(2, Outside(id).Length);
        Factory.Console.Clear(); // the code of the next sign-in is then the only one
        using HttpClient later = await FatherAsync();
        Assert.Single((await GetAsync(later, "/api/v1/notifications/me")).GetProperty("page").GetProperty("items").EnumerateArray(),
            n => Text(n, "link") == $"/conversations/{id}");
    }

    [Fact]
    public async Task ARequest_StaysOpenUntilItsLastDate_AndOneWithoutADateFor14Days()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement offer = await ReadAsync(TryOfferAsync(w.Huda, w.Student));
        (Guid looks, Guid says) = (SourceOf(Offered(offer, "LOOKS")), SourceOf(Offered(offer, "SAYS")));
        Guid dated = Id(await ReadAsync(
            TryOpenAsync(w.Huda, w.Student, [new { sourceId = looks, dueOn = InDays(21) }, new { sourceId = says, dueOn = InDays(2) }]), HttpStatusCode.Created));
        Guid undated = Id(await OpenBothAsync(w));

        foreach ((int later, string status) in new[] { (15, "WaitingForGuardian"), (6, "WaitingForGuardian"), (1, "Closed") })
        {
            MoveTo(days: later, hour: 10);
            await RunJobAsync("conversations.branch-inbox");
            using HttpClient huda = await LaterAsync("huda");
            Assert.Equal((status, "Closed"), (Text(await ReadRequestAsync(huda, dated), "status"), Text(await ReadRequestAsync(huda, undated), "status")));
        }
    }

    [Fact]
    public async Task ReadingARequestWithoutAMessage_ReadsItsNotification()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        Guid id = Id(await OpenBothAsync(w));
        await DrainOutboxAsync();
        using HttpClient father = await FatherAsync();

        await SendAsync(father, HttpMethod.Post, $"{Conversations}/{id}/read", new { }, HttpStatusCode.NoContent);
        await DrainOutboxAsync();

        Assert.False(IsNull(Assert.Single(await ToldAsync(father, Asked)), "readAt"));

        // Once there is a message, the reader says up to which one.
        await SendAsync(w.Huda, HttpMethod.Post, $"{Conversations}/{id}/messages", new { text = "كيف كان؟" }, HttpStatusCode.Created);
        await AssertInvalidAsync(SendVersionedAsync(father, HttpMethod.Post, $"{Conversations}/{id}/read", new { }, null), "messageId");
    }

    [Fact]
    public async Task AReply_WaitsForTheSupervisors_AndAnAnswerForTheGuardians()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        Guid id = Id(await OpenBothAsync(w, "بالتوفيق"));
        using HttpClient father = await FatherAsync();
        Assert.Equal("بالتوفيق", Text(Assert.Single((await ReadRequestAsync(father, id)).GetProperty("messages").EnumerateArray()), "text"));

        await SendAsync(father, HttpMethod.Post, $"{Conversations}/{id}/messages", new { text = "كيف نبدأ؟" }, HttpStatusCode.Created);
        Assert.Equal("WaitingForSupervisor", Text(await ReadRequestAsync(father, id), "status"));
        await SendAsync(w.Huda, HttpMethod.Post, $"{Conversations}/{id}/messages", new { text = "بكلمة واحدة" }, HttpStatusCode.Created);
        Assert.Equal("WaitingForGuardian", Text(await ReadRequestAsync(father, id), "status"));
    }

    [Fact]
    public async Task TheHeadSupervisor_IsToldOfAReply_ToARequestTheyOpenedWithoutAMessage_AndNotOfAnothers()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement offer = await ReadAsync(TryOfferAsync(w.Layla, w.Student));
        Guid own = Id(await ReadAsync(TryOpenAsync(w.Layla, w.Student, [new { sourceId = SourceOf(Offered(offer, "LOOKS")) }]), HttpStatusCode.Created));
        Guid hudas = Id(await OpenBothAsync(w));
        using HttpClient father = await FatherAsync();

        foreach (Guid id in new[] { own, hudas })
        {
            await SendAsync(father, HttpMethod.Post, $"{Conversations}/{id}/messages", new { text = "كيف نبدأ؟" }, HttpStatusCode.Created);
        }

        await DrainOutboxAsync();
        Assert.Equal($"/conversations/{own}", Text(Assert.Single(await ToldAsync(w.Layla, "conversations.message_posted")), "link"));
    }

    [Fact]
    public async Task ARequest_CannotBeMovedToAnotherStudent()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;

        // Huda has a child at the school too: where a Question she opened could go.
        Guid hudas = await RegisterAsync(w.Ahmed, Riyadh, "1800000008");
        await FamilyTests.AddGuardianAsync(w.Ahmed, hudas, new { userId = await HudaIdAsync(), link = new { relation = "Mother", hasAccess = true } });
        Guid id = Id(await OpenBothAsync(w));

        Assert.Empty((await GetAsync(w.Layla, $"{Conversations}/{id}/move/candidates")).EnumerateArray());
        await AssertRefusedAsync(HttpStatusCode.Conflict, "conversations.history.student_not_allowed",
            SendVersionedAsync(w.Layla, HttpMethod.Post, $"{Conversations}/{id}/move", new { studentId = hudas, reason = "خطأ" }, null));
    }

    /// <summary>What was sent on the main channel about the conversation.</summary>
    private string[] Outside(Guid id) =>
        [.. Factory.Console.Lines.Where(l => l.Contains(id.ToString(), StringComparison.Ordinal) && l.Contains("[notifications:console]", StringComparison.Ordinal))];
}
