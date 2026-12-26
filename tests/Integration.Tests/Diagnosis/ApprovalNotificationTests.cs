using System.Net;
using System.Text.Json;
using BuildingBlocks.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 75: who is told of an approval, and the review date of an Under observation outcome.</summary>
public sealed class ApprovalNotificationTests(ApiFactory factory) : ApprovalTestBase(factory)
{
    private const string ApprovedKey = "diagnosis.educational_diagnosis_approved";
    private const string ToReadKey = "diagnosis.educational_diagnosis_to_read";
    private const string ReviewKey = "diagnosis.review_date_reached";

    /// <summary>What must not be in a message: the result, the category and the medical diagnosis.</summary>
    private static readonly string[] Private =
        ["SECRET", "Eligible", "أهلي", "Severe", "DEV", "Developmental", "اضطراب", "Autism", "توحد", "ASD"];

    [Fact]
    public async Task OnApproval_TheCareTeamIsToldInTheApp_AndTheGuardianAlsoGetsALink_WithoutTheResult()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        using HttpClient former = await StaffAsync(w.Ahmed, "faris", Teacher, Riyadh);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        await RemoveMemberAsync(w.Huda, w.Student, await JoinCareTeamAsync(w.World, "faris@masara.test"));
        Submitted s = await SubmitAsync(w);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis,
            Approval(w.World.Catalog.Developmental, s.Decisions, "Eligible", "Severe", "SECRET-RECOMMENDATIONS")));
        await DrainOutboxAsync();

        foreach (HttpClient member in new[] { w.Mohamed, rami })
        {
            JsonElement told = Assert.Single(await ToldAsync(member, ApprovedKey));
            Assert.Equal($"/diagnosis/educational-diagnoses/{w.Diagnosis}", Text(told, "link"));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            AssertPrivate(told.GetRawText());
        }

        string link = $"/my-children/{w.Student}/diagnosis/{w.Diagnosis}";
        JsonElement toGuardian = Assert.Single(await ToldAsync(guardian, ToReadKey));
        Assert.Equal(link, Text(toGuardian, "link"));
        AssertPrivate(toGuardian.GetRawText());

        // Only the guardian's link leaves the app, and nothing about the child with it.
        string line = Assert.Single(Sent());
        Assert.Contains("Sms to +9665******01", line, StringComparison.Ordinal);
        Assert.EndsWith($"| مسارة | http://localhost:4200{link}", line.TrimEnd(), StringComparison.Ordinal);

        // Not the one who approved, nor those who only read or supervise, nor someone who left the care team.
        foreach (HttpClient other in new[] { w.Huda, w.Layla, w.Omar, w.Ahmed, former })
        {
            Assert.Empty(await ToldAsync(other, ApprovedKey));
            Assert.Empty(await ToldAsync(other, ToReadKey));
        }
    }

    [Fact]
    public async Task AMemberWhoApproves_IsNotTold()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid huda = await HudaIdAsync();
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(w.Ahmed, huda, await Factory.RoleIdAsync(Teacher), Riyadh)).StatusCode);
        await JoinCareTeamAsync(w.World, "huda@masara.test");

        await ApproveAsync(await SubmitAsync(w));
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(w.Huda, ApprovedKey));
        Assert.Single(await ToldAsync(w.Mohamed, ApprovedKey));
    }

    [Fact]
    public async Task TheGuardian_GetsOneLinkADayForAStudent_AndEveryMessageInTheApp()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();

        // A brother with the same guardian.
        Guid brother = await RegisterAsync(w.Ahmed, Riyadh, "1800000035");
        await Factory.ExecuteAsync("""
            update students.student_guardians set "UserId" = (select "UserId" from students.student_guardians where "StudentId" = @salem limit 1)
            where "StudentId" = @brother
            """, ("salem", w.Student), ("brother", brother));
        await DrainOutboxAsync();
        Factory.Console.Clear();

        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental);
        await ApproveEmptyAsync(w, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental);
        await DrainOutboxAsync();
        Assert.Single(Sent());

        // The limit is for each student.
        await ApproveEmptyAsync(w, await StartAsync(w.Huda, brother), w.World.Catalog.Developmental);
        await DrainOutboxAsync();
        Assert.Equal(2, Sent().Length);

        // 01:00 of the next day in Riyadh, when it is still the same day in UTC.
        MoveTo(1, 1);
        using HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        Guid next = await StartAsync(huda, w.Student);
        JsonElement section = await PickAsync(huda, next, w.Entries.Psychology);
        await ReadAsync(TrySignAsync(huda, Id(section)));
        await ReadAsync(TryApproveAsync(huda, next, Approval(w.World.Catalog.Developmental, [])));
        await DrainOutboxAsync();
        Assert.Equal(3, Sent().Length);

        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        Assert.Equal(4, (await ToldAsync(guardian, ToReadKey)).Length);
    }

    [Fact]
    public async Task OnTheReviewDate_TheSupervisorsOfTheBranchAreRemindedOnce_InTheAppOnly()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental, "UnderObservation", InDays(2));

        // Without a date nobody is reminded.
        Guid without = await StartAsync(w.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000036"));
        await ApproveEmptyAsync(w, without, w.World.Catalog.Developmental, "UnderObservation");
        JsonElement approved = await GetAsync(w.Huda, DiagnosisUrl(w.Diagnosis));

        // 23:00 of the day before in Riyadh.
        MoveTo(1, 23);
        await RunRemindersAsync();
        Assert.Empty(await RemindersAsync("huda", Riyadh));

        // 01:00 of the day itself, when it is still the day before in UTC.
        Factory.Console.Clear();
        MoveTo(1, 1);
        await RunRemindersAsync();
        await RunRemindersAsync();
        MoveTo(3, 12);
        await RunRemindersAsync();

        // The one who approved it is told too: nobody acted.
        foreach (string name in new[] { "huda", "reem" })
        {
            JsonElement reminder = Assert.Single(await RemindersAsync(name, Riyadh));
            Assert.Equal($"/diagnosis/educational-diagnoses/{w.Diagnosis}", Text(reminder, "link"));
            Assert.Contains("سالم", Text(reminder, "bodyAr"), StringComparison.Ordinal);
            AssertPrivate(reminder.GetRawText());
        }

        Assert.Empty(await RemindersAsync("omar", Jeddah));
        Assert.Empty(await RemindersAsync("layla", null));
        Assert.Empty(Sent());

        // The reminder changes nothing in the diagnosis.
        using HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        Assert.Equal(approved.GetRawText(), (await GetAsync(huda, DiagnosisUrl(w.Diagnosis))).GetRawText());
    }

    private string[] Sent() => [.. Factory.Console.Lines.Where(l => l.Contains("[notifications:console]", StringComparison.Ordinal))];

    private static void AssertPrivate(string message) =>
        Assert.All(Private, told => Assert.DoesNotContain(told, message, StringComparison.Ordinal));

    private async Task RunRemindersAsync()
    {
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == "diagnosis.review-reminders").RunAsync(CancellationToken.None);
        }

        await DrainOutboxAsync();
    }

    private async Task<JsonElement[]> RemindersAsync(string name, Guid? branch)
    {
        using HttpClient client = await Factory.SignInAsync($"{name}@masara.test", NewPassword, branch);
        return await ToldAsync(client, ReviewKey);
    }
}
