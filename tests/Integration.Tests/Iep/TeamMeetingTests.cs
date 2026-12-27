using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 82: the optional team meeting of an IEP, with its signed copy.</summary>
public sealed class TeamMeetingTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string NoMeeting = "iep.team_meeting.not_found";
    private const string NoCopy = "iep.team_meeting.copy_not_found";

    [Fact]
    public async Task ASupervisorRecordsTheMeeting_OnADraftAndOnAnActiveIep_AndCorrectsIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        Assert.True(IsNull(iep, "teamMeeting"));

        JsonElement read = await ReadAsync(TryRecordAsync(w.Huda, iep, InDays(-2), " محمد وولي الأمر ", Version(iep)));

        JsonElement meeting = read.GetProperty("teamMeeting");
        Assert.Equal((InDays(-2), "محمد وولي الأمر", "huda"), (Text(meeting, "heldOn"), Text(meeting, "attendees"), NameOf(meeting.GetProperty("recordedBy"))));
        Assert.True(IsNull(meeting, "signedCopy"));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal("TeamMeetingRecorded", Text(line, "kind"));
        Assert.Equal([("heldOn", null, InDays(-2)), ("attendees", null, "محمد وولي الأمر")], ChangesOf(line));

        // On the Active IEP it is the same one that is corrected.
        await ActivateAsync(w, iep);
        read = await ReadAsync(TryRecordAsync(w.Layla, iep, InDays(-1), "محمد وولي الأمر"));
        Assert.Equal((InDays(-1), "huda"), (Text(read.GetProperty("teamMeeting"), "heldOn"), NameOf(read.GetProperty("teamMeeting").GetProperty("recordedBy"))));
        Assert.Equal([("heldOn", InDays(-2), InDays(-1))], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
        int lines = (await HistoryAsync(w.Huda, iep)).Length;
        await ReadAsync(TryRecordAsync(w.Huda, iep, InDays(-1), "محمد وولي الأمر"));
        Assert.Equal(lines, (await HistoryAsync(w.Huda, iep)).Length);

        await SetStatusAsync(Id(iep), "Completed");
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryRecordAsync(w.Huda, iep, InDays(0), "محمد"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryAttachAsync(w.Huda, iep));
        Assert.Equal(InDays(-1), Text((await OnlyIepAsync(w.Mohamed, w.Student)).GetProperty("teamMeeting"), "heldOn"));
    }

    [Fact]
    public async Task TheMeeting_IsChecked_AndOnlySupervisorsRecordIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);

        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, "team-meeting", new { attendees = " " }), "heldOn", "attendees");
        await AssertInvalidAsync(TryRecordAsync(w.Huda, iep, InDays(0), new string('a', 1001)), "attendees");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.team_meeting.in_future", TryRecordAsync(w.Huda, iep, InDays(1), "محمد"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoMeeting, TryAttachAsync(w.Huda, iep));
        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Put, "team-meeting", new { heldOn = InDays(0), attendees = "محمد" }));
        await ReadAsync(TryRecordAsync(w.Huda, iep, InDays(0), "محمد"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryAttachAsync(w.Mohamed, iep));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryAttachAsync(w.Omar, iep));

        byte[] large = new byte[10 * 1024 * 1024 + 1];
        Pdf.CopyTo(large, 0);
        await AssertInvalidAsync(TryAttachAsync(w.Huda, iep, "empty.pdf", []), "file");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.team_meeting.file_too_large", TryAttachAsync(w.Huda, iep, "large.pdf", large));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.team_meeting.file_type", TryAttachAsync(w.Huda, iep, "meeting.pdf", Workbook()));
    }

    [Fact]
    public async Task WhoReadsTheIep_OpensTheSignedCopy_AndOnlySupervisorsSeeAReplacedOneAndTheLog()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryRecordAsync(w.Huda, iep, InDays(0), "محمد"));
        JsonElement first = (await ReadAsync(TryAttachAsync(w.Huda, iep, "first.pdf", "%PDF-1.7 first"u8.ToArray()))).GetProperty("teamMeeting").GetProperty("signedCopy");
        Assert.Equal(("first.pdf", "application/pdf", "huda"), (Text(first, "fileName"), Text(first, "contentType"), NameOf(first.GetProperty("attachedBy"))));
        await AssertOpensAsync(sara, iep, Id(first), "%PDF-1.7 first");
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, OpenCopyAsync(w.Omar, iep, Id(first)));

        JsonElement meeting = (await ReadAsync(TryAttachAsync(w.Layla, iep, "second.pdf"))).GetProperty("teamMeeting");

        Assert.Equal("second.pdf", Text(meeting.GetProperty("signedCopy"), "fileName"));
        Assert.Equal("first.pdf", Text(Assert.Single(meeting.GetProperty("earlierCopies").EnumerateArray()), "fileName"));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal("MeetingCopyAttached", Text(line, "kind"));
        Assert.Equal([("signedCopy", "first.pdf", "second.pdf")], ChangesOf(line));

        await AssertOpensAsync(w.Huda, iep, Id(first), "%PDF-1.7 first");
        await AssertOpensAsync(w.Mohamed, iep, Id(meeting.GetProperty("signedCopy")), "%PDF-1.7 made up");
        Assert.True(IsNull((await OnlyIepAsync(w.Mohamed, w.Student)).GetProperty("teamMeeting"), "earlierCopies"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NoCopy, OpenCopyAsync(w.Mohamed, iep, Id(first)));

        // The refusals are not in the log.
        JsonElement[] openings = await ListAsync(w.Layla, $"{CopyUrl(iep, Id(first))}/openings");
        Assert.Equal((2, "huda"), (openings.Length, NameOf(openings[0].GetProperty("openedBy"))));
        foreach (HttpClient reader in new[] { w.Mohamed, sara, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NoCopy, reader.GetAsync(TestApi.Url($"{CopyUrl(iep, Id(first))}/openings")));
        }
    }

    private static Task<HttpResponseMessage> TryRecordAsync(HttpClient client, JsonElement iep, string heldOn, string attendees, uint? version = null) =>
        TryPutAsync(client, iep, "team-meeting", new { heldOn, attendees }, version);

    private static async Task<HttpResponseMessage> TryAttachAsync(HttpClient client, JsonElement iep, string fileName = "meeting.pdf", byte[]? content = null)
    {
        using MultipartFormDataContent form = new() { { new ByteArrayContent(content ?? Pdf), "file", fileName } };
        return await client.PutAsync(TestApi.Url($"{IepUrl(Id(iep))}/team-meeting/signed-copy"), form);
    }

    private static string CopyUrl(JsonElement iep, Guid copy) => $"{IepUrl(Id(iep))}/team-meeting/signed-copies/{copy}";

    private static Task<HttpResponseMessage> OpenCopyAsync(HttpClient client, JsonElement iep, Guid copy) =>
        client.GetAsync(TestApi.Url($"{CopyUrl(iep, copy)}/file"));

    private static async Task AssertOpensAsync(HttpClient client, JsonElement iep, Guid copy, string content)
    {
        using HttpResponseMessage opened = await OpenCopyAsync(client, iep, copy);
        Assert.Equal((HttpStatusCode.OK, content), (opened.StatusCode, await opened.Content.ReadAsStringAsync()));
    }
}
