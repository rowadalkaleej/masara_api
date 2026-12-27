using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>A request that waited for another change goes by what the caller may do once it is its turn, and not by what they could do when it was
/// sent.</summary>
public sealed class IepRightsAfterLockTests(ApiFactory factory) : IepReviewTestBase(factory)
{
    private const string MoveTheStudent =
        "update students.students set \"BranchId\" = (select \"Id\" from organization.branches where \"Code\" = 'JED') where \"Id\" = @student";

    private const string EmptyTheCareTeam =
        "update diagnosis.student_care_team_members set \"RemovedAt\" = now(), \"RemovedBy\" = \"AddedBy\" where \"StudentId\" = @student";

    [Fact]
    public async Task ASupervisorWhoseStudentMovedMeanwhile_FindsNoIep_WhateverTheyWantedToDo()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        string before = (await OnlyIepAsync(w.Layla, w.Student)).GetRawText();
        int lines = (await HistoryAsync(w.Layla, iep)).Length;
        (string Code, Func<Task<HttpResponseMessage>> Send)[] requests =
        [
            (IepNotFound, () => TryPutAsync(w.Huda, iep, "placement", new { kind = "ResourceRoom" })),
            (IepNotFound, () => TryPutAsync(w.Huda, iep, "guardian-view", new { guardianSees = GoalsAndServices.Append("Placement") })),
            (IepNotFound, () => TryCorrectBaselineAsync(w.Huda, iep, Own(iep, "Counts to ten"), 5, InDays(0))),
            (IepNotFound, () => TryCancelIepAsync(w.Huda, iep)),
            (IepNotFound, () => TryPrepareNextAsync(w.Huda, iep)),
            (IepNotFound, () => w.Huda.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/print"))),
            (StudentIepsNotFound, () => TryMakeDraftAsync(w.Huda, w.Student)),
        ];
        foreach ((string code, Func<Task<HttpResponseMessage>> send) in requests)
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, code, AfterAnotherChangeAsync(w, MoveTheStudent, send));
            await Factory.ExecuteAsync("update students.students set \"BranchId\" = @riyadh where \"Id\" = @student", ("riyadh", Riyadh), ("student", w.Student));
        }

        Assert.Equal(before, (await OnlyIepAsync(w.Layla, w.Student)).GetRawText());
        Assert.Equal(lines, (await HistoryAsync(w.Layla, iep)).Length);
        Assert.Empty(await ListAsync(w.Layla, $"{IepUrl(Id(iep))}/printings"));
    }

    [Fact]
    public async Task ACareTeamMemberWhoLeftItMeanwhile_FindsNoIep_WhateverTheyWantedToDo()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", Review(iep, InDays(0))));
        iep = await ReadAsync(TryPostAsync(w.Mohamed, iep, "consultations", Consultation("النطق")));
        string consultation = $"consultations/{Id(iep.GetProperty("sections").GetProperty("consultation").GetProperty("entries")[0])}";
        string before = (await OnlyIepAsync(w.Layla, w.Student)).GetRawText();
        Func<Task<HttpResponseMessage>>[] requests =
        [
            () => TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]),
            () => TryEditObjectiveAsync(w.Mohamed, iep, Own(iep, "Counts to ten"), o => o["priority"] = 5),
            () => TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", ForAll(time)),
            () => TryPostAsync(w.Mohamed, iep, "consultations", Consultation("القراءة")),
            () => TryPutAsync(w.Mohamed, iep, consultation, Consultation("القراءة")),
            () => TryPutAsync(w.Mohamed, iep, $"{UrlOfReview(iep)}/my-view", new { text = "تحسّن" }),
        ];
        foreach (Func<Task<HttpResponseMessage>> send in requests)
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, AfterAnotherChangeAsync(w, EmptyTheCareTeam, send));
            await Factory.ExecuteAsync(
                "update diagnosis.student_care_team_members set \"RemovedAt\" = null, \"RemovedBy\" = null where \"StudentId\" = @student", ("student", w.Student));
        }

        Assert.Equal(before, (await OnlyIepAsync(w.Layla, w.Student)).GetRawText());
    }

    /// <summary>The IEP ended too, and still the refusal is that of a reader.</summary>
    [Fact]
    public async Task ASupervisorWhoOnlyReadsByNow_IsRefusedAsAReader()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);

        HttpResponseMessage refused = await AfterAnotherChangeAsync(
            w,
            """
            update identity.user_role_assignments set "RoleId" = (select "Id" from identity.roles where "SystemKey" = 'academic_coordinator')
                where "UserId" = (select "Id" from identity.users where "NormalizedEmail" = 'HUDA@MASARA.TEST');
            update iep.ieps set "Status" = 'Cancelled', "EndedAt" = now(), "EndedBy" = "CreatedBy", "EndedHow" = 'Cancelled', "CancelReason" = 'By mistake'
                where "StudentId" = @student
            """,
            () => TryPutAsync(w.Huda, iep, "placement", new { kind = "ResourceRoom" }));

        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, Task.FromResult(refused));
    }

    private object Consultation(string topic) => new { heldOn = InDays(0), participants = "محمد", topic };
}
