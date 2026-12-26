using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 78: the reminder of the "activate by" date, and what a change of the care team, made in Diagnosis, means
/// for the IEP.</summary>
public sealed class IepFollowUpTests(ApiFactory factory) : IepTestBase(factory)
{
    private const string NearKey = "iep.activation_near";
    private const string ReassignKey = "iep.objectives_to_reassign";

    [Fact]
    public async Task ThreeDaysBeforeTheDate_TheSupervisorsOfTheBranchAreRemindedOnce()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await DraftAsync(w);
        string activateBy = InDays(14);
        Assert.Equal(activateBy, Text(iep, "activateBy"));

        // 23:00 of the day before in Riyadh.
        MoveTo(10, 23);
        await RunRemindersAsync();
        Assert.Empty(await ToldLaterAsync("huda", Riyadh, NearKey));

        // 01:00 of the day itself, when it is still the day before in UTC.
        MoveTo(1, 1);
        await RunRemindersAsync();
        await RunRemindersAsync();
        MoveTo(5, 12);
        await RunRemindersAsync();

        // The one who approved the diagnosis is told too: nobody acted.
        foreach (string name in new[] { "huda", "reem" })
        {
            JsonElement told = Assert.Single(await ToldLaterAsync(name, Riyadh, NearKey));
            Assert.Equal(IepLink(iep), Text(told, "link"));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.Contains(activateBy, Text(told, "bodyEn"), StringComparison.Ordinal);
        }

        Assert.Empty(await ToldLaterAsync("omar", Jeddah, NearKey));
        Assert.Empty(await ToldLaterAsync("layla", null, NearKey));

        // It changes nothing on the IEP, its version included, and after the date nothing is blocked.
        using HttpClient huda = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        Assert.Equal(iep.GetRawText(), (await OnlyIepAsync(huda, w.Student)).GetRawText());
        await ReadAsync(TryPutAsync(huda, iep, "family-priorities", new { text = "النوم" }, Version(iep)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NobodyIsReminded_OfAnIepThatIsNoLongerADraft_NorOfAStudentWhoLeft(bool left)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        if (left)
        {
            await WithdrawAsync(w.Ahmed, w.Student);
            await DrainOutboxAsync();
        }
        else
        {
            await SetStatusAsync(Id(iep), "Active");
        }

        MoveTo(12, 10);
        await RunRemindersAsync();

        Assert.Empty(await ToldLaterAsync("huda", Riyadh, NearKey));
    }

    [Fact]
    public async Task WhoJoinsTheCareTeamInDiagnosis_ReadsTheIepAtOnce_AndWhoLeavesDoesNot()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        JsonElement iep = await DraftAsync(w);
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, rami.GetAsync(TestApi.Url(IepUrl(Id(iep)))));

        // Nothing is delivered in between.
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement read = await GetAsync(rami, IepUrl(Id(iep)));
        Assert.Equal([w.MohamedId, ramiId], read.GetProperty("careTeam").EnumerateArray().Select(m => Id(m.GetProperty("user"))).OrderBy(id => id == ramiId));

        await RemoveMemberAsync(w.Huda, w.Student, ramiId);
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, rami.GetAsync(TestApi.Url(IepUrl(Id(iep)))));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(reem, ReassignKey));

        // Mohamed is responsible for the objective.
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, w.Mohamed.GetAsync(TestApi.Url(IepUrl(Id(iep)))));
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await ToldAsync(reem, ReassignKey));
        Assert.Equal(IepLink(iep), Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        foreach (HttpClient other in new[] { w.Huda, w.Omar, w.Layla, w.Mohamed })
        {
            Assert.Empty(await ToldAsync(other, ReassignKey));
        }

        // The objective keeps the name until a Supervisor gives it to somebody else.
        read = await GetAsync(w.Huda, IepUrl(Id(iep)));
        Assert.Empty(read.GetProperty("careTeam").EnumerateArray());
        Assert.Equal(w.MohamedId, Id(Assert.Single(ObjectivesOf(read)).GetProperty("responsible")));
    }

    [Fact]
    public async Task NobodyIsAskedToReassign_WhenTheMemberIsBack_NorOnAnIepThatIsNoLongerOpen()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        JsonElement iep = await DraftAsync(w);

        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await AddMemberAsync(w.Huda, w.Student, w.MohamedId);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(reem, ReassignKey));

        await SetStatusAsync(Id(iep), "Completed");
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(reem, ReassignKey));

        // On an Active IEP they are asked.
        await AddMemberAsync(w.Huda, w.Student, w.MohamedId);
        await SetStatusAsync(Id(iep), "Active");
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(reem, ReassignKey));
    }

    private Task RunRemindersAsync() => RunJobAsync("iep.activation-reminders");
}
