using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 81: the consultation log of an Active IEP.</summary>
public sealed class ConsultationTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string EntryNotYours = "iep.consultation.not_yours";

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
    public async Task ASupervisorCorrectsOrRemovesAnEntry_AndItKeepsItsAuthor()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "consultations", Entry("النطق", InDays(0))));
        string url = $"consultations/{Id(Entries(read)[0])}";

        // Also not who wrote it.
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
    public async Task WhoAddedAnEntry_CorrectsIt_AndTheHistoryKeepsTheOldText()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await ReadAsync(TryPostAsync(w.Huda, iep, "consultations", Entry("السلوك", InDays(-1))));
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "consultations", Entry("النطق", InDays(0), "تمارين")));
        (string own, string ofHuda) = ($"consultations/{Id(Entries(read)[0])}", $"consultations/{Id(Entries(read)[1])}");

        // The entry says it to each reader: that of Mohamed first, then that of Huda.
        foreach ((HttpClient client, bool[] may) in new (HttpClient, bool[])[]
        {
            (w.Mohamed, [true, false]), (w.Huda, [true, true]), (w.Layla, [true, true]), (rami, [false, false]), (sara, [false, false]),
        })
        {
            Assert.Equal(may, Entries(await OnlyIepAsync(client, w.Student)).Select(e => Is(e, "canEdit")));
        }

        await AssertRefusedAsync(HttpStatusCode.Forbidden, EntryNotYours, TryPutAsync(rami, iep, own, Entry("القراءة", InDays(0))));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, EntryNotYours, TryPutAsync(w.Mohamed, iep, ofHuda, Entry("القراءة", InDays(0))));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryPutAsync(sara, iep, own, Entry("القراءة", InDays(0))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPutAsync(w.Omar, iep, own, Entry("القراءة", InDays(0))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.consultation.not_found",
            TryPutAsync(w.Mohamed, iep, $"consultations/{Guid.CreateVersion7()}", Entry("القراءة", InDays(0))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryPutAsync(w.Mohamed, iep, own, Entry("القراءة", InDays(0)), Version(read) + 1));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.consultation.in_future", TryPutAsync(w.Mohamed, iep, own, Entry("القراءة", InDays(1))));
        await DrainOutboxAsync();
        int told = (await ToldAsync(rami, ServiceEditedKey)).Length;

        read = await ReadAsync(TryPutAsync(w.Mohamed, iep, own, Entry("القراءة", InDays(0)), Version(read)));

        JsonElement entry = Entries(read)[0];
        Assert.Equal(("القراءة", w.MohamedId, w.MohamedId), (Text(entry, "topic"), Id(entry.GetProperty("addedBy")), Id(entry.GetProperty("correctedBy"))));
        JsonElement line = (await HistoryAsync(w.Huda, iep))[0];
        Assert.Equal(("ConsultationChanged", w.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("topic", "النطق", "القراءة"), ("outcome", "تمارين", null)], ChangesOf(line));
        await DrainOutboxAsync();
        Assert.Equal(told + 1, (await ToldAsync(rami, ServiceEditedKey)).Length);
    }

    [Fact]
    public async Task WhoAddedAnEntry_NoLongerCorrectsIt_OffTheCareTeam_OrOnceTheIepEnded()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "consultations", Entry("النطق", InDays(0))));
        string own = $"consultations/{Id(Entries(read)[0])}";

        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPutAsync(w.Mohamed, iep, own, Entry("القراءة", InDays(0))));
        await AddMemberAsync(w.Huda, w.Student, w.MohamedId);
        await ReadAsync(TryPutAsync(w.Mohamed, iep, own, Entry("القراءة", InDays(0))));

        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPutAsync(w.Mohamed, iep, own, Entry("النطق", InDays(0))));
        foreach (HttpClient client in new[] { w.Mohamed, w.Huda })
        {
            Assert.False(Is(Assert.Single(Entries(await OnlyIepAsync(client, w.Student))), "canEdit"));
        }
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
