using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 85: a Draft IEP that was made by mistake is deleted, with a reason that an administrator reads in the audit
/// log.</summary>
public sealed class DraftDeletionTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string DraftOnly = "iep.deletion.draft_only";
    private const string InUse = "iep.deletion.in_use";
    private const string NearKey = "iep.activation_near";
    private const string RejectedKey = "iep.pending_objective_rejected";

    [Fact]
    public async Task ADraft_GoesWithAllThatHangsOnIt_AndTheAuditLogSaysWhoWhenAndWhy()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await TwoObjectivesAsync(w);
        Guid model = await StrategyAsync(w, "MODEL");
        (Guid speech, Guid social, Guid time, Guid homework) =
            (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "SOCIAL"), await AccommodationAsync(w, "TIME"), await AccommodationAsync(w, "HOMEWORK"));
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId, goal: "SECRET-GOAL", outsideCentre: "SECRET-CENTRE")));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId, activities: "SECRET-SUGGESTED")));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", new { accommodationId = time, forAllSubjects = true, note = "SECRET-NOTE" }));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", new { accommodationId = homework, forAllSubjects = true }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = "SECRET-DOSE" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "SECRET-PRIORITY" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "team-meeting", new { heldOn = InDays(0), attendees = "SECRET-ATTENDEE" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "sections", new { section = "FamilyRole" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", new
        {
            behaviour = "SECRET-BEHAVIOUR", likelyReason = "Attention", strategyIds = new[] { model }, responsibleId = w.MohamedId, replacementBehaviour = "يرفع يده",
            whatToDo = "نمدح", objectiveId = Id(ObjectiveNamed(iep, "SAYS")),
        }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "Work", expectedDate = "2031-01-01" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "transition-plan/actions", new { description = "SECRET-ACTION", responsibleId = w.MohamedId, dueDate = InDays(50) }));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"], Words(new { en = "SECRET-WORDS" })));
        await ReadAsync(TryRejectObjectiveAsync(w.Huda, iep, Own(iep, "SECRET-WORDS")));
        await GetAsync(w.Layla, $"{IepUrl(Id(iep))}/print");
        await DrainOutboxAsync();
        MoveTo(11, 10);
        await RunJobAsync("iep.activation-reminders");
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient later = await LaterAsync("reem");
        using HttpClient mohamed = await MohamedAsync();
        Assert.NotEmpty(await LinksToAsync(later, iep));
        await AssertWaitingAsync(mohamed, RejectedKey, waiting: 1, handled: 0);
        iep = await OnlyIepAsync(huda, w.Student);
        Assert.True(Is(iep, "canDelete"));

        foreach (string? none in new[] { null, "", "  " })
        {
            await AssertInvalidAsync(TryDeleteDraftAsync(huda, iep, none), "reason");
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryDeleteDraftAsync(huda, iep, version: Version(iep) + 1));
        using (HttpResponseMessage deleted = await TryDeleteDraftAsync(huda, iep, " كانت لطالب آخر. ", Version(iep)))
        {
            Assert.True(deleted.StatusCode == HttpStatusCode.NoContent, await deleted.Content.ReadAsStringAsync());
        }

        // It is gone, also for the ones who know its address.
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, huda.GetAsync(TestApi.Url(IepUrl(Id(iep)))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, huda.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/history")));
        Assert.Empty(await ListIepsAsync(huda, w.Student));
        Assert.Empty(await ListAsync(mohamed, "/api/v1/iep/pending-objectives/mine"));

        // What was told of it stays in the list, leads nowhere, and waits for nobody.
        await DrainOutboxAsync();
        foreach (HttpClient client in new[] { huda, later, mohamed })
        {
            Assert.Empty(await LinksToAsync(client, iep));
        }

        await AssertWaitingAsync(later, DraftCreatedKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(later, NearKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(mohamed, RejectedKey, waiting: 0, handled: 1);

        // An administrator reads who did it, when and why.
        using HttpClient ahmed = await AhmedAsync();
        JsonElement why = Assert.Single(await AuditAsync(ahmed, "IepDeletion", Id(iep)));
        Assert.Equal(("Create", "huda@masara.test", "كانت لطالب آخر."),
            (Text(why, "action"), Text(why, "userEmail"), Text(why.GetProperty("newValues"), "Reason")));
        Assert.Equal([await Factory.UserIdAsync("layla@masara.test")],
            why.GetProperty("newValues").GetProperty("PrintedBy").EnumerateArray().Select(p => p.GetGuid()));
        Assert.InRange(why.GetProperty("timestamp").GetDateTimeOffset(), Factory.Clock.GetUtcNow().AddMinutes(-5), Factory.Clock.GetUtcNow());
        JsonElement gone = (await AuditAsync(ahmed, "IndividualPlan", Id(iep)))[0];
        Assert.Equal(("Delete", "huda@masara.test"), (Text(gone, "action"), Text(gone, "userEmail")));
        Assert.Contains(await AuditAsync(ahmed, "SessionService"), r => Text(r, "action") == "Delete");

        // None of what was written about the student is in it.
        Assert.Equal(0, await Factory.ScalarAsync<long>(
            "select count(*) from shared.audit_logs where coalesce(old_values::text, '') || coalesce(new_values::text, '') like '%SECRET-%' and module = 'iep'"));
    }

    [Fact]
    public async Task AfterIt_ANewDraftCanBeMade_AlsoWhenTheStudentHasNoIepLeft()
    {
        using SectionWorld w = await SectionWorldAsync();
        string url = $"{IepsOf(w.Student)}/new-draft";
        JsonElement iep = await DraftAsync(w);
        Assert.False(Is(await GetAsync(w.Huda, url), "canMake"));
        await DeleteAsync(w.Huda, iep);

        Assert.True(Is(await GetAsync(w.Huda, url), "canMake"));
        Assert.False(Is(await GetAsync(w.Mohamed, url), "canMake"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, w.Omar.GetAsync(TestApi.Url(url)));
        JsonElement made = await ReadAsync(TryMakeDraftAsync(w.Huda, w.Student), HttpStatusCode.Created);
        Assert.Equal(w.Diagnosis, made.GetProperty("educationalDiagnosisId").GetGuid());

        // A next IEP that was prepared by mistake leaves the current one as it was, and can be prepared again.
        iep = await ActivateAsync(w, made);
        JsonElement next = await PrepareNextAsync(w.Huda, iep);
        await ReadAsync(TryPostAsync(w.Huda, next, "carry-over", new { objectiveIds = new[] { Id(Own(iep, "Counts to ten")) } }));
        await DeleteAsync(w.Huda, next);
        Assert.Equal(iep.GetRawText(), (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
        await PrepareNextAsync(w.Huda, iep);
    }

    [Fact]
    public async Task AnIepThatWasEverActive_IsNeverDeleted_NorOneThatWasCancelled()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement draft = await DraftAsync(w);
        await ReadAsync(TryCancelIepAsync(w.Huda, draft));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryDeleteDraftAsync(w.Huda, draft));

        JsonElement iep = await ActivateAsync(w, await ReadAsync(TryMakeDraftAsync(w.Huda, w.Student), HttpStatusCode.Created));
        Assert.False(Is(iep, "canDelete"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryDeleteDraftAsync(w.Huda, iep));
        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryDeleteDraftAsync(w.Huda, iep));
        await ReadAsync(TryReopenAsync(w.Huda, iep, InDays(50)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryDeleteDraftAsync(w.Huda, iep));
    }

    [Theory]
    [InlineData("class-timetable")]
    [InlineData("team-meeting/signed-copy")]
    public async Task ADraftWithAnAttachment_IsKept(string part)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPutAsync(w.Huda, iep, "team-meeting", new { heldOn = InDays(0), attendees = "محمد" }));
        Assert.True(Is(await OnlyIepAsync(w.Huda, w.Student), "canDelete"));
        using MultipartFormDataContent file = new() { { new ByteArrayContent(Pdf), "file", "file.pdf" } };
        await ReadAsync(w.Huda.PutAsync(TestApi.Url($"{IepUrl(Id(iep))}/{part}"), file));

        await AssertKeptAsync(w, iep, "Attachment");
    }

    /// <summary>No route records one on a Draft, so it is put there.</summary>
    [Fact]
    public async Task ADraftWithAReview_IsKept()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await Factory.ExecuteAsync(
            """
            insert into iep.iep_reviews ("Id", "IepId", "ReviewedOn", "Recommendations", "RecordedBy", "RecordedAt")
            values (@id, @iep, current_date, 'نواصل', @by, now())
            """, ("id", Guid.CreateVersion7()), ("iep", Id(iep)), ("by", await HudaIdAsync()));

        await AssertKeptAsync(w, iep, "Review");
    }

    /// <summary>A Draft never gets one, so it is put there.</summary>
    [Fact]
    public async Task ADraftWithASession_IsKept()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await Factory.ExecuteAsync(
            """
            insert into iep.iep_sessions ("Id", "SessionServiceId", "Number", "ProviderId", "Minutes", "Status", "Priority")
            select @id, "Id", 1, "ProviderId", "SessionMinutes", 'Planned', 'Normal' from iep.iep_session_services where "IepId" = @iep
            """, ("id", Guid.CreateVersion7()), ("iep", Id(iep)));

        await AssertKeptAsync(w, iep, "Session");
    }

    [Fact]
    public async Task WhatWasNotToldYet_IsNotToldOfADeletedDraft()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "ResourceRoom" }));
        await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await DeleteAsync(w.Huda, iep);
        await DrainOutboxAsync();

        // Some of it can have gone out before the Draft was deleted. Then it leads nowhere any more.
        foreach (HttpClient client in new[] { w.Huda, w.Mohamed })
        {
            Assert.Empty(await LinksToAsync(client, iep));
        }

        await AssertWaitingAsync(w.Huda, "iep.pending_objective_sent", waiting: 0, handled: (await ToldAsync(w.Huda, "iep.pending_objective_sent")).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletionAndAnActivationAtOnce_DoOneOfTheTwo(bool deleteFirst)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        Func<Task<HttpResponseMessage>> delete = () => TryDeleteDraftAsync(w.Layla, iep);
        Func<Task<HttpResponseMessage>> activate = () => TryActivateAsync(w.Huda, iep, InDays(100));

        HttpResponseMessage[] answers = await InTurnAsync(w, deleteFirst ? [delete, activate] : [activate, delete]);

        if (deleteFirst)
        {
            Assert.Equal(HttpStatusCode.NoContent, answers[0].StatusCode);
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, Task.FromResult(answers[1]));
            Assert.Empty(await ListIepsAsync(w.Huda, w.Student));
        }
        else
        {
            await ReadAsync(Task.FromResult(answers[0]));
            await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, Task.FromResult(answers[1]));
            Assert.Equal("Active", Text(await OnlyIepAsync(w.Huda, w.Student), "status"));
        }
    }

    private static async Task AssertKeptAsync(SectionWorld w, JsonElement iep, string keeps)
    {
        JsonElement refused = await ReadAsync(TryDeleteDraftAsync(w.Huda, iep), HttpStatusCode.Conflict);
        Assert.Equal((InUse, keeps), (Text(refused, "code"), Assert.Single(Strings(refused, "keeps"))));
        Assert.False(Is(await OnlyIepAsync(w.Huda, w.Student), "canDelete"));
        Assert.Equal([false], (await ListIepsAsync(w.Huda, w.Student)).Select(i => Is(i, "canDelete")));
    }

    private static async Task DeleteAsync(HttpClient client, JsonElement iep)
    {
        using HttpResponseMessage deleted = await TryDeleteDraftAsync(client, iep);
        Assert.True(deleted.StatusCode == HttpStatusCode.NoContent, await deleted.Content.ReadAsStringAsync());
    }

    /// <summary>What the one signed in was told that leads to the IEP.</summary>
    private static async Task<JsonElement[]> LinksToAsync(HttpClient client, JsonElement iep) =>
    [
        .. (await GetAsync(client, "/api/v1/notifications/me?pageSize=100")).GetProperty("page").GetProperty("items").EnumerateArray()
            .Where(n => Text(n, "link") == IepLink(iep)),
    ];
}
