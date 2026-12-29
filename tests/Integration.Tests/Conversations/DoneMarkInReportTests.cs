using System.Net;
using System.Text.Json;
using Integration.Tests.Iep;

namespace Integration.Tests.Conversations;

/// <summary>A progress report has the results of the staff, and nothing of what a guardian marked done at home.</summary>
public sealed class DoneMarkInReportTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string Requests = "/api/v1/conversations/activity-requests";
    private const string Note = "نظر إلينا على العشاء";

    [Fact]
    public async Task AReportMadeAfterADoneMark_IsAsTheOneBeforeIt_AndHoldsNothingOfIt()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await PractiseAsync(r);
        await ShowAsync(r.Huda, r.Iep, "GoalsAndObjectives", "Services", "Progress", "FamilyRole");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement before = await CreateAsync(r.Huda, r.Iep);

        await MarkDoneAsync(r, father);
        JsonElement after = await CreateAsync(r.Huda, r.Iep);

        // The activity itself is in both, as something that the family can do.
        Assert.Equal("Look at him", Text(Assert.Single(ContentOf(after).GetProperty("atHome").EnumerateArray().ToArray()).GetProperty("instruction"), "en"));
        Assert.Equal(ContentOf(before).GetRawText(), ContentOf(after).GetRawText());
        await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, after, Letter))));
        foreach (JsonElement read in new[]
        {
            after, await GetAsync(r.Huda, ReportUrl(after)), await GetAsync(r.Mohamed, ReportUrl(after)), await GetAsync(father, MyReport(r.World.Student, after)),
        })
        {
            Assert.DoesNotContain(Note, read.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain(TestFile.Image().Name, read.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("doneMark", read.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Huda asks the Father for "Look at him", and he marks it done with a note and a photo.</summary>
    private static async Task MarkDoneAsync(Recording r, HttpClient father)
    {
        JsonElement offer = await GetAsync(r.Huda, $"{Requests}/offer?studentId={r.World.Student}");
        JsonElement offered = offer.GetProperty("activities").EnumerateArray().Single(a => Text(a.GetProperty("instruction"), "en") == "Look at him");
        JsonElement request = await SendAsync(
            r.Huda, HttpMethod.Post, Requests,
            new { studentId = r.World.Student, title = "أنشطة الأسبوع", activities = new[] { new { sourceId = offered.GetProperty("sourceId").GetGuid() } } },
            HttpStatusCode.Created);
        JsonElement activity = Assert.Single(request.GetProperty("activityRequest").GetProperty("activities").EnumerateArray().ToArray());

        JsonElement done = await ActivityRequestTestBase.DoneWithPhotoAsync(father, Id(request), Id(activity), Note, [TestFile.Image()]);

        Assert.Equal(Note, Text(done.GetProperty("done"), "note"));
    }
}
