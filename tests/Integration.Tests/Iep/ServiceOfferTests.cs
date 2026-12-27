using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 80: which services are offered for an IEP.</summary>
public sealed class ServiceOfferTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    [Fact]
    public async Task TheLinkedServicesComeFirst_AndNothingIsAddedByTheSystem()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid standard = await ServiceAsync(w, "A-STANDARD", linked: false);
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/standard-set/{standard}", null, HttpStatusCode.NoContent);
        await ServiceAsync(w, "Z-LINKED", "Group", 30, 3);
        Guid hidden = await ServiceAsync(w, "HIDDEN", linked: false);
        JsonElement iep = await DraftAsync(w);
        Assert.Empty(SessionServices(iep));
        Assert.Empty(SupportServices(iep));

        // A care team member picks from it too, to suggest a support service.
        foreach (HttpClient client in new[] { w.Huda, w.Layla, w.Mohamed })
        {
            JsonElement[] services = Offered(await ServiceOfferAsync(client, iep), "services");
            Assert.Equal([("Z-LINKED", true), ("A-STANDARD", false)], services.Select(s => (Text(s, "code"), Is(s, "isLinked"))));
            Assert.Equal(("Group", 30, 3), (Text(services[0], "mode"), Number(services[0], "sessionMinutes"), Number(services[0], "sessionsPerWeek")));
        }

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.not_offered",
            TryPostAsync(w.Huda, iep, "session-services", Session(hidden, w.MohamedId)));

        // Somebody deactivates the service while the page is open.
        Guid gone = await ServiceAsync(w, "GONE");
        Assert.Contains(Offered(await ServiceOfferAsync(w.Huda, iep), "services"), s => Text(s, "code") == "GONE");
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/services/{gone}/deactivate", null, HttpStatusCode.OK);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.not_offered",
            TryPostAsync(w.Huda, iep, "session-services", Session(gone, w.MohamedId)));
    }

    [Fact]
    public async Task TheAgeRangeOfTheIep_NarrowsTheOffer_AndTheRestStaysInReach()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid young, Guid old) = (await AgeRangeAsync(w, "YOUNG", 0, 1), await AgeRangeAsync(w, "OLD", 1100, 1200));
        await ServiceAsync(w, "EVERY-AGE");
        (Guid forYoung, Guid forOld) = (await ServiceAsync(w, "FOR-YOUNG"), await ServiceAsync(w, "FOR-OLD"));
        await EditEntryAsync(w, $"{Catalog}/services/{forYoung}", ageRanges: [young]);
        await EditEntryAsync(w, $"{Catalog}/services/{forOld}", ageRanges: [old]);
        JsonElement iep = await DraftAsync(w);

        // Without an Age range, only what is for every age.
        Assert.True(IsNull(iep, "ageRange"));
        Assert.Equal(("EVERY-AGE", "FOR-OLD FOR-YOUNG"), Codes(await ServiceOfferAsync(w.Huda, iep)));

        await ReadAsync(TryPutAsync(w.Huda, iep, "age-range", new { ageRangeId = young }));
        JsonElement offer = await ServiceOfferAsync(w.Huda, iep);
        Assert.Equal(("EVERY-AGE FOR-YOUNG", "FOR-OLD"), Codes(offer));
        Assert.Equal(1, Number(offer, "otherAgesCount"));
        Assert.Equal("Entry OLD", Text(Assert.Single(Offered(offer, "otherAges")[0].GetProperty("ageRanges").EnumerateArray()), "nameEn"));

        await AddSessionAsync(w.Huda, iep, Session(forOld, w.MohamedId));

        static (string Services, string OtherAges) Codes(JsonElement offer) =>
            (string.Join(' ', Offered(offer, "services").Select(s => Text(s, "code"))), string.Join(' ', Offered(offer, "otherAges").Select(s => Text(s, "code"))));
    }

    [Fact]
    public async Task TheOffer_IsForWhoPicksFromIt()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await DraftAsync(w);

        foreach (string part in new[] { "services/offer", "services/staff" })
        {
            string url = $"{IepUrl(Id(iep))}/{part}";
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.suggestions.care_team_only", sara.GetAsync(TestApi.Url(url)));
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, w.Omar.GetAsync(TestApi.Url(url)));
        }
    }

    [Fact]
    public async Task AServiceOfAnIep_KeepsItsNames_AndCannotBeDeletedInTheCatalog()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid session, Guid support) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "SOCIAL"));
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(session, w.MohamedId));

        // What only waits as a suggestion counts too.
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(support, w.MohamedId)));
        await EditEntryAsync(w, $"{Catalog}/services/{session}", nameEn: "Renamed");
        Assert.Equal("Entry SPEECH", Text(SessionServices(await OnlyIepAsync(w.Huda, w.Student))[0].GetProperty("service"), "nameEn"));

        foreach (Guid service in new[] { session, support })
        {
            JsonElement refused = await SendAsync(w.Layla, HttpMethod.Delete, $"{Catalog}/services/{service}", null, HttpStatusCode.Conflict);
            Assert.Contains(refused.GetProperty("usage").EnumerateArray(), u => Text(u, "kind") == "iep.ieps" && Number(u, "count") == 1);
        }
    }

    private static Task<JsonElement> ServiceOfferAsync(HttpClient client, JsonElement iep) => GetAsync(client, $"{IepUrl(Id(iep))}/services/offer");

    private static JsonElement[] Offered(JsonElement offer, string list) => [.. offer.GetProperty(list).EnumerateArray()];
}
