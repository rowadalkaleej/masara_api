using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>A Branch Manager and an Academic Coordinator read the work on diagnoses and IEPs and are not told of it. Huda acts, and Reem is another Supervisor.</summary>
public sealed class ReadingRolesNotificationTests(ApiFactory factory) : ReschedulingTestBase(factory)
{
    private const string Referrals = $"{Diagnosis}/referrals";

    [Fact]
    public async Task FromTheReferralToTheSessions_ABranchManagerAndAnAcademicCoordinator_AreToldNothing()
    {
        using SectionWorld w = await TuesdayAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "manager", BranchManager, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid declined = Id(await ReferAsync(w.Mohamed, await RegisterAsync(w.Ahmed, Riyadh, "1800000002")));
        await DrainOutboxAsync();
        await SendAsync(w.Huda, HttpMethod.Post, $"{Referrals}/{declined}/decline", new { reason = "لا حاجة إلى تشخيص." }, HttpStatusCode.OK);

        Submitted submitted = await SubmitAsync(w);
        await DrainOutboxAsync();
        await ApproveAsync(submitted);
        await DrainOutboxAsync();
        JsonElement iep = await ActivateSpeechAsync(w, await OnlyIepAsync(w.Huda, w.Student));
        JsonElement speech = Assert.Single(SessionServices(iep));
        await PlaceAsync(w.Huda, Id(speech), Wednesday);
        await PlaceAsync(w.Huda, Id(speech), Thursday);
        await ApproveWeekAsync(w.Huda);
        await StartAndLeaveAsync(w.Mohamed, (await SessionsOfAsync(w.Huda, iep, speech)).Single(s => NumberIn(s) == 3));
        await SchoolWorld.AddDayOffAsync(w.Huda, Riyadh, "إجازة", Wednesday);
        await SchoolWorld.MarkAbsentAsync(w.Huda, Riyadh, w.MohamedId, Thursday);
        await DrainOutboxAsync();
        await ReadAsync(TryCancelIepAsync(w.Huda, iep));
        await DrainOutboxAsync();

        Assert.Empty(await BellAsync(manager));
        Assert.Empty(await BellAsync(coordinator));

        // There was something to tell at each step.
        string[] told = await BellAsync(reem);
        Assert.All(["diagnosis.referral_submitted", "diagnosis.educational_diagnosis_submitted", DraftCreatedKey, DayOffKey, AbsenceKey], key => Assert.Contains(key, told));
    }

    [Fact]
    public async Task ABranchManagerWhoSentAReferral_IsToldOfTheDecisionOnIt_AndOfNothingElse()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient manager = await StaffAsync(w.Ahmed, "manager", BranchManager, Riyadh);
        using HttpClient other = await StaffAsync(w.Ahmed, "other", BranchManager, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        Guid referral = Id(await ReferAsync(manager, w.Student));
        await DrainOutboxAsync();
        Assert.Empty(await BellAsync(manager));

        await SendAsync(w.Huda, HttpMethod.Post, $"{Referrals}/{referral}/accept", null, HttpStatusCode.OK);
        await DrainOutboxAsync();

        Assert.Equal(["diagnosis.referral_accepted"], await BellAsync(manager));
        Assert.Empty(await BellAsync(other));
        Assert.Empty(await BellAsync(coordinator));
    }

    private static Task<JsonElement> ReferAsync(HttpClient client, Guid student) =>
        SendAsync(client, HttpMethod.Post, Referrals, new { studentId = student, report = "لا يتابع الدرس." }, HttpStatusCode.Created);

    /// <summary>The key of everything they were told.</summary>
    private static async Task<string[]> BellAsync(HttpClient client) =>
        [.. (await GetAsync(client, "/api/v1/notifications/me?pageSize=100")).GetProperty("page").GetProperty("items").EnumerateArray().Select(n => Text(n, "templateKey")!)];
}
