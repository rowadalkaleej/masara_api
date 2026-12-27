using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the consultation log of an Active IEP.</summary>
public sealed class ConsultationTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    [Fact]
    public async Task ACareTeamMemberAndTheSupervisors_LogConsultations_OnAnActiveIepOnly()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await DraftAsync(w);
        Assert.False(Is(SectionOf(iep, "consultation"), "canAddEntry"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.consultation.active_only", TryPostAsync(w.Mohamed, iep, "consultations", Entry("النطق", InDays(0))));

        await SetStatusAsync(Id(iep), "Active");
        Assert.True(Is(SectionOf(await OnlyIepAsync(w.Mohamed, w.Student), "consultation"), "canAddEntry"));
        Assert.False(Is(SectionOf(await OnlyIepAsync(sara, w.Student), "consultation"), "canAddEntry"));

        // The section is hidden on the standard template: the first entry brings it on the IEP.
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "consultations", Entry("النطق", InDays(-3), "تمارين", "أسبوعان")));
        await ReadAsync(TryPostAsync(w.Huda, iep, "consultations", Entry("السلوك", InDays(0))));
        JsonElement read = await ReadAsync(TryPostAsync(w.Layla, iep, "consultations", Entry("القراءة", InDays(-1))));

        Assert.True(IsShown(read, "consultation") && HasEntry(read, "consultation"));
        Assert.Equal([("السلوك", "huda"), ("القراءة", "layla")], Entries(read).Take(2).Select(e => (Text(e, "topic"), NameOf(e.GetProperty("addedBy")))));
        JsonElement first = Entries(read)[2];
        Assert.Equal((InDays(-3), "محمد والأخصائية", "النطق", "تمارين", "أسبوعان"),
            (Text(first, "heldOn"), Text(first, "participants"), Text(first, "topic"), Text(first, "outcome"), Text(first, "notes")));
        Assert.Equal(w.MohamedId, Id(first.GetProperty("addedBy")));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[2];
        Assert.Equal(("ConsultationAdded", w.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal(["heldOn", "participants", "outcome", "notes"], ChangesOf(line).Select(c => c.Field));

        // Told as of every edit, and to no other module: the guardian never sees it.
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);
        Assert.Equal(0, await RaisedAsync("IepSectionChanged"));

        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.consultation.care_team_only", TryPostAsync(sara, iep, "consultations", Entry("النطق", InDays(0))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPostAsync(w.Omar, iep, "consultations", Entry("النطق", InDays(0))));
        await SetStatusAsync(Id(iep), "Completed");
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPostAsync(w.Mohamed, iep, "consultations", Entry("النطق", InDays(0))));
    }

    [Fact]
    public async Task OnlyASupervisorCorrectsOrRemovesAnEntry_AndItKeepsItsAuthor()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "consultations", Entry("النطق", InDays(0))));
        string url = $"consultations/{Id(Entries(read)[0])}";

        // Also not who wrote it.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryPutAsync(w.Mohamed, iep, url, Entry("القراءة", InDays(0))));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryDeleteAsync(w.Mohamed, iep, url));

        read = await ReadAsync(TryPutAsync(w.Huda, iep, url, Entry("القراءة", InDays(0), "كتاب كل أسبوع")));
        JsonElement entry = Assert.Single(Entries(read));
        Assert.Equal((w.MohamedId, "huda"), (Id(entry.GetProperty("addedBy")), NameOf(entry.GetProperty("correctedBy"))));
        Assert.Equal([("topic", "النطق", "القراءة"), ("outcome", null, "كتاب كل أسبوع")], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));

        read = await ReadAsync(TryDeleteAsync(w.Layla, iep, url));
        Assert.Empty(Entries(read));
        Assert.Equal("ConsultationRemoved", Text((await HistoryAsync(w.Huda, iep))[0], "kind"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.consultation.not_found", TryDeleteAsync(w.Layla, iep, url));
    }

    [Fact]
    public async Task AnEntry_IsChecked()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");

        await AssertInvalidAsync(TryPostAsync(w.Mohamed, iep, "consultations", new { topic = " " }), "heldOn", "participants", "topic");
        await AssertInvalidAsync(TryPostAsync(w.Mohamed, iep, "consultations", Entry(new string('a', 201), InDays(0), new string('a', 2001))), "topic", "outcome");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.consultation.in_future", TryPostAsync(w.Mohamed, iep, "consultations", Entry("النطق", InDays(1))));
        Assert.Single(await HistoryAsync(w.Huda, iep));
    }

    private static object Entry(string topic, string heldOn, string? outcome = null, string? notes = null) =>
        new { heldOn, participants = " محمد والأخصائية ", topic, outcome, notes };

    private static JsonElement[] Entries(JsonElement iep) => [.. SectionOf(iep, "consultation").GetProperty("entries").EnumerateArray()];
}
