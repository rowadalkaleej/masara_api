using System.Net;
using System.Text.Json;
using Conversations.Contracts;
using Integration.Tests.Diagnosis;
using Integration.Tests.Erasure;
using Integration.Tests.Students;
using Students.Contracts.Erasure;

namespace Integration.Tests.Conversations;

/// <summary>A guardian marks an activity done, and where the mark shows.</summary>
public sealed class DoneMarkTests(ApiFactory factory) : ActivityRequestTestBase(factory)
{
    private static readonly string[] ShownToGuardians = ["FamilyRole", "Progress", "GoalsAndObjectives"];

    [Fact]
    public async Task AGuardian_MarksAnActivityDone_WithANoteAndAPhoto_OrWithNeither()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        (Guid id, Guid looks, Guid says) = (Id(opened), Id(Activities(opened)[0]), Id(Activities(opened)[1]));
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync();
        Guid fatherId = await FatherIdAsync();

        await DoneWithPhotoAsync(father, id, looks, " نظر إلينا ", [TestFile.Image()]);
        await ReadAsync(TryDoneAsync(aunt, id, says), HttpStatusCode.Created);

        foreach (HttpClient reader in new[] { aunt, w.Huda })
        {
            JsonElement read = await ReadRequestAsync(reader, id);
            JsonElement done = Activities(read)[0].GetProperty("done");
            Assert.Equal((fatherId, "نظر إلينا"), (done.GetProperty("by").GetProperty("userId").GetGuid(), Text(done, "note")));
            Assert.Equal(Factory.Clock.GetUtcNow(), done.GetProperty("at").GetDateTimeOffset(), TimeSpan.FromMinutes(1));
            HttpResponseMessage photo = await reader.GetAsync(TestApi.Url($"{Conversations}/{id}/attachments/{Id(done.GetProperty("photo"))}"));
            Assert.Equal(TestFile.Image().Content, await photo.Content.ReadAsByteArrayAsync());

            JsonElement plain = Activities(read)[1].GetProperty("done");
            Assert.True(IsNull(plain, "note") && IsNull(plain, "photo"));

            // Each is a line as well, and neither changes the status.
            Assert.Equal(["ActivityDone", "ActivityDone"], Lines(read).Select(l => Text(l, "kind")));
            JsonElement line = Lines(read)[0];
            Assert.Equal((fatherId, "نظر إلينا"), (line.GetProperty("by").GetProperty("userId").GetGuid(), Text(line.GetProperty("activity"), "note")));
            Assert.Equal("Entry LOOKS", Text(line.GetProperty("activity").GetProperty("objective"), "en"));
            Assert.Equal("WaitingForGuardian", Text(read, "status"));
        }
    }

    [Fact]
    public async Task AMark_TakesNoScore_AndNothingButOneImage()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        (Guid id, Guid looks) = (Id(opened), Id(Activities(opened)[0]));
        using HttpClient father = await FatherAsync();

        foreach (object scored in new object[] { new { note = "جيد", score = 8 }, new { result = 5 } })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await TryDoneAsync(father, id, looks, scored)).StatusCode);
        }

        await DoneWithPhotoAsync(father, id, looks, "جيد", [TestFile.Image()], HttpStatusCode.BadRequest, ("score", "8"));
        Assert.Equal("conversations.attachments.image_required", Text(await DoneWithPhotoAsync(father, id, looks, null, [TestFile.Pdf()], HttpStatusCode.BadRequest), "code"));
        Assert.Equal("conversations.attachments.too_large",
            Text(await DoneWithPhotoAsync(father, id, looks, null, [TestFile.Image((int)AttachmentLimits.ImageMaxBytes + 1)], HttpStatusCode.BadRequest), "code"));
        await DoneWithPhotoAsync(father, id, looks, null, [TestFile.Image(), TestFile.Image()], HttpStatusCode.BadRequest);
        await AssertInvalidAsync(TryDoneAsync(father, id, looks, new { note = new string('س', 4001) }), "note");

        Assert.True(IsNull(Activities(await ReadRequestAsync(father, id))[0], "done"));
    }

    [Fact]
    public async Task OnlyAGuardianWithAccess_MarksAndTakesOff()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        (Guid id, Guid looks, Guid says) = (Id(opened), Id(Activities(opened)[0]), Id(Activities(opened)[1]));
        using HttpClient father = await FatherAsync();
        using HttpClient mother = await MotherAsync();
        using HttpClient sara = await SaraAsync();
        await ReadAsync(TryDoneAsync(father, id, says), HttpStatusCode.Created);
        Guid mark = Id(Activities(await ReadRequestAsync(father, id))[1].GetProperty("done"));

        // Mohamed is on the care team, first outside the conversation and then in it, to write.
        await AssertRefusedAsync(HttpStatusCode.NotFound, "conversations.conversations.not_found", TryDoneAsync(w.Mohamed, id, looks));
        await SendAsync(w.Huda, HttpMethod.Post, $"{Conversations}/{id}/members", new { userId = w.MohamedId, permission = "ReadAndWrite" }, HttpStatusCode.Created);
        foreach (HttpClient staff in new[] { w.Huda, w.Layla, w.Mohamed, sara })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, $"{Codes}.marking_not_allowed", TryDoneAsync(staff, id, looks));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, $"{Codes}.marking_not_allowed", TryTakeOffAsync(staff, id, mark));
            Assert.False(Is((await ReadRequestAsync(staff, id)).GetProperty("activityRequest"), "canMark"));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, "conversations.conversations.not_found", TryDoneAsync(mother, id, looks));
        await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.activity_not_found", TryDoneAsync(father, id, Guid.CreateVersion7()));
        await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.mark_not_found", TryTakeOffAsync(father, id, Guid.CreateVersion7()));
    }

    [Fact]
    public async Task TwoGuardiansAtOnce_GiveOneMark()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        (Guid id, Guid looks) = (Id(opened), Id(Activities(opened)[0]));
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync();

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from conversations.conversations where \"Id\" = @id for update", [("id", id)],
            () => TryDoneAsync(father, id, looks, new { note = "الأول" }), () => TryDoneAsync(aunt, id, looks, new { note = "الثاني" }));

        await ReadAsync(Task.FromResult(answers[0]), HttpStatusCode.Created);
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.already_done", Task.FromResult(answers[1]));
        Assert.Equal("الأول", Text(Assert.Single(DoneMarks(await OnlyIepAsync(w.Huda, w.Student))), "note"));
    }

    /// <summary>The aunt was taken off Salem, and her account went with the other child she had.</summary>
    [Fact]
    public async Task TheMarksOfAGuardianWhoseAccountWasErased_AreStillThere_WithoutTheirName()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        (Guid id, Guid looks, Guid says) = (Id(opened), Id(Activities(opened)[0]), Id(Activities(opened)[1]));
        using (HttpClient aunt = await AuntAsync())
        {
            await ReadAsync(TryDoneAsync(aunt, id, looks), HttpStatusCode.Created);
            await ReadAsync(TryDoneAsync(aunt, id, says), HttpStatusCode.Created);
            await TakeOffAsync(aunt, id, Id(Activities(await ReadRequestAsync(aunt, id))[1].GetProperty("done")));
        }

        Guid auntId = await Factory.UserIdAsync("aunt@parents.test");
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000010");
        await FamilyTests.AddGuardianAsync(w.Ahmed, other, new { userId = auntId, link = new { relation = "Aunt", hasAccess = true } });
        await SendAsync(w.Ahmed, HttpMethod.Delete, $"{Students}/{w.Student}/parents/{auntId}", null, HttpStatusCode.NoContent);
        await Factory.Services.EraseAsync(other, ErasureParts.All);

        JsonElement read = await ReadRequestAsync(w.Huda, id);
        Assert.True(IsNull(Activities(read)[0].GetProperty("done"), "by"));
        Assert.Equal(["ActivityDone", "ActivityDone", "ActivityUndone"], Lines(read).Select(l => Text(l, "kind")));
        Assert.All(Lines(read), l => Assert.True(IsNull(l, "by")));
        Assert.True(IsNull(Assert.Single(DoneMarks(await OnlyIepAsync(w.Huda, w.Student))), "by"));
    }

    [Fact]
    public async Task AnyGuardianWithAccess_TakesAMarkOff_WhichLeavesTwoLinesAndTellsNobody()
    {
        (SectionWorld w, JsonElement iep) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        (Guid id, Guid looks) = (Id(opened), Id(Activities(opened)[0]));
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync();
        await DrainOutboxAsync();
        long told = await NotificationsAsync();
        await DoneWithPhotoAsync(father, id, looks, "بالخطأ", [TestFile.Image()]);
        Guid mark = Id(Activities(await ReadRequestAsync(aunt, id))[0].GetProperty("done"));

        await using (LiveClient huda = await LiveClient.ConnectAsync(w.Huda))
        {
            await TakeOffAsync(aunt, id, mark);
            Assert.Equal(id, (await huda.SkipToAsync("activitiesChanged")).Guid("conversationId"));
        }

        await Factory.LiveRequests.WhenNoneAsync().WaitAsync(TimeSpan.FromSeconds(20));

        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.mark_removed", TryTakeOffAsync(father, id, mark));
        JsonElement read = await ReadRequestAsync(w.Huda, id);
        Assert.True(IsNull(Activities(read)[0], "done"));
        Assert.Equal(["ActivityDone", "ActivityUndone"], Lines(read).Select(l => Text(l, "kind")));
        Assert.DoesNotContain("بالخطأ", read.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("WaitingForGuardian", Text(read, "status"));
        Assert.Equal(HttpStatusCode.NotFound, (await w.Huda.GetAsync(TestApi.Url($"{Conversations}/{id}/attachments/{mark}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TryOpenPhotoAsync(w.Huda, iep, mark)).StatusCode);
        Assert.Empty(DoneMarks(await OnlyIepAsync(w.Huda, w.Student)));
        await DrainOutboxAsync();
        Assert.Equal(told, await NotificationsAsync());

        // It can be done again.
        await ReadAsync(TryDoneAsync(father, id, looks), HttpStatusCode.Created);
    }

    [Fact]
    public async Task TheIep_ListsTheMarks_ForTheSupervisorsAndTheCareTeamOnly_AndNothingElseOfItChanges()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement before = await OnlyIepAsync(w.Huda, w.Student);
        await DoneWithPhotoAsync(father, Id(opened), Id(Activities(opened)[0]), "ملاحظة الأب", [TestFile.Image()]);

        // Mohamed is not in the conversation.
        foreach (HttpClient reader in new[] { w.Huda, w.Layla, w.Mohamed })
        {
            JsonElement iep = await OnlyIepAsync(reader, w.Student);
            JsonElement mark = Assert.Single(DoneMarks(iep));
            Assert.Equal(("ملاحظة الأب", "Look at him"), (Text(mark, "note"), Text(mark.GetProperty("instruction"), "en")));
            Assert.Equal("واجب.png", Text(mark, "photoName"));
            HttpResponseMessage photo = await TryOpenPhotoAsync(reader, iep, Id(mark));
            Assert.Equal(TestFile.Image().Content, await photo.Content.ReadAsByteArrayAsync());
        }

        JsonElement after = await OnlyIepAsync(w.Huda, w.Student);
        Guid markId = Id(DoneMarks(after)[0]);
        foreach (HttpClient other in new[] { sara, w.Ahmed })
        {
            JsonElement iep = await OnlyIepAsync(other, w.Student);
            Assert.False(SectionOf(iep, "familyRole").TryGetProperty("doneMarks", out _));
            await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.family_role.photo_not_found", TryOpenPhotoAsync(other, iep, markId));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryOpenPhotoAsync(father, after, markId));
        await ReadAsync(TryPutAsync(w.Huda, after, "guardian-view", new { guardianSees = ShownToGuardians }));
        Assert.DoesNotContain("ملاحظة الأب", (await GetAsync(father, $"/api/v1/iep/my-children/{w.Student}/ieps")).GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("ملاحظة الأب", (await GetAsync(w.Huda, $"{IepUrl(Id(after))}/print")).GetRawText(), StringComparison.Ordinal);

        // The IEP is as it was: its objectives with what they reached, and its version.
        Assert.Equal(Version(before), Version(after));
        Assert.Equal(ObjectivesOf(before).Select(o => o.GetRawText()), ObjectivesOf(after).Select(o => o.GetRawText()));
    }

    [Fact]
    public async Task OnceTheIepHasEnded_NoMarkIsSetOrTakenOff_AndMessagesGoOn()
    {
        (SectionWorld w, JsonElement iep) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        (Guid id, Guid looks, Guid says) = (Id(opened), Id(Activities(opened)[0]), Id(Activities(opened)[1]));
        using HttpClient father = await FatherAsync();
        await ReadAsync(TryDoneAsync(father, id, says), HttpStatusCode.Created);
        Guid mark = Id(Activities(await ReadRequestAsync(father, id))[1].GetProperty("done"));
        JsonElement toDo = Assert.Single(await ToDoAsync(father));
        Assert.Equal((id, w.Student, 1), (toDo.GetProperty("conversationId").GetGuid(), toDo.GetProperty("studentId").GetGuid(), toDo.GetProperty("count").GetInt32()));

        await ReadAsync(TryCancelIepAsync(w.Huda, iep));

        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.iep_ended", TryDoneAsync(father, id, looks));
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.iep_ended", TryTakeOffAsync(father, id, mark));
        JsonElement read = await ReadRequestAsync(father, id);
        Assert.Equal((false, true), (Is(read.GetProperty("activityRequest"), "canMark"), Is(read.GetProperty("activityRequest"), "isIepEnded")));
        Assert.Equal("WaitingForGuardian", Text(read, "status"));
        Assert.Empty(await ToDoAsync(father));
        await SendAsync(father, HttpMethod.Post, $"{Conversations}/{id}/messages", new { text = "شكرا" }, HttpStatusCode.Created);
        await SendAsync(w.Huda, HttpMethod.Post, $"{Conversations}/{id}/close", null, HttpStatusCode.NoContent);
        Assert.Single(DoneMarks(await OnlyIepAsync(w.Huda, w.Student)));
    }

    [Fact]
    public async Task TheHome_AsksForWhatIsNotDone_UntilItIsDoneOrTheRequestIsClosed()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement first = await OpenBothAsync(w);
        JsonElement second = await OpenBothAsync(w);
        using HttpClient father = await FatherAsync();
        using HttpClient mother = await MotherAsync();
        Assert.Equal([(Id(first), 2), (Id(second), 2)], (await ToDoAsync(father)).Select(t => (t.GetProperty("conversationId").GetGuid(), t.GetProperty("count").GetInt32())));
        Assert.Empty(await ToDoAsync(mother));

        foreach (JsonElement activity in Activities(first))
        {
            await ReadAsync(TryDoneAsync(father, Id(first), Id(activity)), HttpStatusCode.Created);
        }

        await SendAsync(w.Huda, HttpMethod.Post, $"{Conversations}/{Id(second)}/close", null, HttpStatusCode.NoContent);
        Assert.Empty(await ToDoAsync(father));

        // As a message is: accepted after closing. A mark does not open the conversation again.
        await ReadAsync(TryDoneAsync(father, Id(second), Id(Activities(second)[0])), HttpStatusCode.Created);
        Assert.Equal("Closed", Text(await ReadRequestAsync(father, Id(second)), "status"));
    }

    [Fact]
    public async Task InAHiddenConversation_NothingIsMarked_AndTheIepListsNothingOfIt()
    {
        (SectionWorld w, _) = await AtHomeAsync();
        using SectionWorld world = w;
        JsonElement opened = await OpenBothAsync(w);
        (Guid id, Guid looks, Guid says) = (Id(opened), Id(Activities(opened)[0]), Id(Activities(opened)[1]));
        using HttpClient father = await FatherAsync();
        await ReadAsync(TryDoneAsync(father, id, says), HttpStatusCode.Created);

        await SendAsync(w.Layla, HttpMethod.Post, $"{Conversations}/{id}/hide", new { reason = "بالخطأ" }, HttpStatusCode.NoContent);

        await AssertRefusedAsync(HttpStatusCode.NotFound, "conversations.conversations.not_found", TryDoneAsync(father, id, looks));
        Assert.Empty(await ToDoAsync(father));
        Assert.Empty(DoneMarks(await OnlyIepAsync(w.Huda, w.Student)));
        Assert.Equal(2, Activities(await ReadRequestAsync(w.Layla, id)).Length);
    }

    private Task<long> NotificationsAsync() => Factory.ScalarAsync<long>("select count(*) from notifications.notifications");
}
