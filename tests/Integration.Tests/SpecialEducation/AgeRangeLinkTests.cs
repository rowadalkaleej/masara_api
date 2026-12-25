using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>Catalog entries linked to Age ranges: linked to none an entry fits every age, and a link never adds it to the
/// offer.</summary>
public sealed class AgeRangeLinkTests(ApiFactory factory) : AgeRangeTestBase(factory)
{
    [Fact]
    public async Task AnEntry_IsLinkedToNoAgeRange_ToOne_OrToSeveral()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid young = await RangeAsync(layla, "YOUNG", 0, 36);
        Guid older = await RangeAsync(layla, "OLDER", 36, 72);
        using HttpClient mohamed = await MohamedAsync();

        foreach (string kind in LinkableKinds)
        {
            Guid entry = await LinkableAsync(layla, place, kind, "ENTRY");
            string url = $"{Catalog}/{kind}/{entry}";
            foreach ((Guid[] ranges, string[] codes) in new[]
                     {
                         (Array.Empty<Guid>(), Array.Empty<string>()), ([young], ["YOUNG"]), ([older, young], ["OLDER", "YOUNG"]), ([older], ["OLDER"]), ([], []),
                     })
            {
                Assert.Equal(codes, LinkedRanges(await LinkToRangesAsync(layla, url, HttpStatusCode.OK, ranges)));
                Assert.Equal(codes, LinkedRanges(await GetAsync(mohamed, url)));

                // The list names them too, so an objective shows them wherever it is listed.
                Assert.Equal(codes, LinkedRanges((await ItemsAsync(mohamed, $"{Catalog}/{kind}")).Single(i => Id(i) == entry)));
            }

            // Only the Head Supervisor links, and only to an Age range.
            await LinkToRangesAsync(mohamed, url, HttpStatusCode.Forbidden, young);
            await LinkToRangesAsync(layla, url, HttpStatusCode.BadRequest, place.Discipline);
        }
    }

    [Fact]
    public async Task AnAgeRange_ShowsWhatIsLinkedToIt_ByKind()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid young = await RangeAsync(layla, "YOUNG", 0, 36);
        Guid older = await RangeAsync(layla, "OLDER", 36, 72);
        foreach (string kind in LinkableKinds)
        {
            await LinkableAsync(layla, place, kind, "BOTH", young, older);
            await LinkableAsync(layla, place, kind, "OLDER-ONLY", older);
            await LinkableAsync(layla, place, kind, "EVERY-AGE");
        }

        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal(LinkableKinds.Select(k => $"{k} BOTH").Order(StringComparer.Ordinal), (await LinkedToRangeAsync(mohamed, young)).Order(StringComparer.Ordinal));
        Assert.Equal(LinkableKinds.SelectMany(k => new[] { $"{k} BOTH", $"{k} OLDER-ONLY" }).Order(StringComparer.Ordinal),
            (await LinkedToRangeAsync(mohamed, older)).Order(StringComparer.Ordinal));

        await SendAsync(mohamed, HttpMethod.Get, $"{Ranges}/{place.Discipline}/links", null, HttpStatusCode.NotFound);
        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, $"{Ranges}/{young}/links", null, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ASkillItem_IsNotLinkedToAnAgeRange_AndKeepsItsOwnMonths()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid item = await CreateAsync(layla, SkillItems, Named("ITEM", parentId: place.SkillArea,
            attributes: new { type = "YesNo", discipline = place.Discipline, ageFromMonths = 7, ageToMonths = 13 }));
        await SendAsync(layla, HttpMethod.Put, $"{Catalog}/standard-set/{item}", null, HttpStatusCode.NoContent);
        string before = (await GetAsync(layla, $"{SkillItems}/{item}")).GetRawText();

        Guid range = await RangeAsync(layla, "YOUNG", 0, 12);
        await LinkToRangesAsync(layla, $"{SkillItems}/{item}", HttpStatusCode.BadRequest, range);
        await EditRangeAsync(layla, range, "YOUNG", 6, 10);
        await RangeAsync(layla, "OLDER", 10, 20);
        Assert.Equal(before, (await GetAsync(layla, $"{SkillItems}/{item}")).GetRawText());

        JsonElement offered = Assert.Single(await OfferAsync(layla, "skill-items"));
        Assert.Empty(RangesOf(offered));
        Assert.Equal(7, offered.GetProperty("attributes").GetProperty("ageFromMonths").GetInt32());
        Assert.Equal(13, offered.GetProperty("attributes").GetProperty("ageToMonths").GetInt32());
    }

    [Fact]
    public async Task TheOffer_SaysWhichAgeRangesAnEntryIsLinkedTo_AndALinkNeverPutsOneInIt()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid diagnosis = await DiagnosisAsync(layla, "DX", await CategoryAsync(layla, "CAT"));
        string[] kinds = [.. LinkableKinds.Intersect(OfferedKinds)];
        Dictionary<string, (Guid Linked, Guid Standard, Guid Neither)> entries = [];
        foreach (string kind in kinds)
        {
            (Guid linked, Guid standard, Guid neither) = entries[kind] =
                (await LinkableAsync(layla, place, kind, "LINKED"), await LinkableAsync(layla, place, kind, "STANDARD"), await LinkableAsync(layla, place, kind, "NEITHER"));
            await LinkAsync(layla, $"{Diagnoses}/{diagnosis}", linked);
            await SendAsync(layla, HttpMethod.Put, $"{Catalog}/standard-set/{standard}", null, HttpStatusCode.NoContent);
        }

        using HttpClient mohamed = await MohamedAsync();
        Dictionary<string, string> without = [];
        foreach (string kind in kinds)
        {
            JsonElement[] offer = await OfferAsync(mohamed, kind, diagnosis);
            Assert.Equal(["LINKED", "STANDARD"], Codes(offer));
            Assert.All(offer, e => Assert.Empty(RangesOf(e)));
            without[kind] = string.Join('\n', offer.Select(e => e.GetRawText()));
        }

        // A range nothing is linked to changes no offer. An entry linked to one is offered where it was, and nowhere else.
        Guid older = await RangeAsync(layla, "OLDER", 36, 72);
        Guid young = await RangeAsync(layla, "YOUNG", 0, 36);
        foreach (string kind in kinds)
        {
            Assert.Equal(without[kind], string.Join('\n', (await OfferAsync(mohamed, kind, diagnosis)).Select(e => e.GetRawText())));
            await LinkToRangesAsync(layla, $"{Catalog}/{kind}/{entries[kind].Linked}", HttpStatusCode.OK, older, young);
            await LinkToRangesAsync(layla, $"{Catalog}/{kind}/{entries[kind].Neither}", HttpStatusCode.OK, young);

            JsonElement[] offer = await OfferAsync(mohamed, kind, diagnosis);
            Assert.Equal(["LINKED", "STANDARD"], Codes(offer));
            Assert.Equal(["YOUNG", "OLDER"], RangesOf(offer.Single(e => Id(e) == entries[kind].Linked)));
            Assert.Empty(RangesOf(offer.Single(e => Id(e) == entries[kind].Standard)));
        }

        // With what a step needs to narrow the list to an age.
        JsonElement range = (await OfferAsync(mohamed, "services", diagnosis)).Single(e => Id(e) == entries["services"].Linked).GetProperty("ageRanges")[0];
        Assert.Equal(young, Id(range));
        Assert.Equal("Range YOUNG", range.GetProperty("nameEn").GetString());
        Assert.Equal((0, 36), (range.GetProperty("startMonths").GetInt32(), range.GetProperty("endMonths").GetInt32()));
        Assert.True(range.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task AnOfferedObjective_AndAFittingSessionForm_ComeWithTheirAgeRanges()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid older = await RangeAsync(layla, "OLDER", 36, 72);
        Guid young = await RangeAsync(layla, "YOUNG", 0, 36);
        Guid objective = await LinkableAsync(layla, place, "objectives", "OBJ");
        Guid item = Id((await ItemsAsync(layla, $"{SkillItems}?search=ITEM-OBJ")).Single());
        Guid form = await LinkableAsync(layla, place, "session-forms", "FORM");
        using HttpClient mohamed = await MohamedAsync();
        Assert.Empty(RangesOf(await ObjectiveAsync()));
        Assert.Empty(RangesOf(await FormAsync()));

        await LinkToRangesAsync(layla, $"{Objectives}/{objective}", HttpStatusCode.OK, older, young);
        await LinkToRangesAsync(layla, $"{SessionForms}/{form}", HttpStatusCode.OK, young);
        Assert.Equal(["YOUNG", "OLDER"], RangesOf(await ObjectiveAsync()));
        Assert.Equal(["YOUNG"], RangesOf(await FormAsync()));

        async Task<JsonElement> ObjectiveAsync() => Assert.Single((await GetAsync(mohamed, $"{SkillItems}/{item}/objectives")).EnumerateArray());

        async Task<JsonElement> FormAsync() =>
            (await GetAsync(mohamed, $"{SessionForms}/fitting?disciplines={place.Discipline}")).EnumerateArray().Single(f => Id(f) == form);
    }

    private static async Task<JsonElement[]> OfferAsync(HttpClient client, string kind, Guid? diagnosis = null) =>
        [.. (await GetAsync(client, $"{Catalog}/offer/{kind}{(diagnosis is null ? string.Empty : $"?diagnoses={diagnosis}")}")).EnumerateArray()];
}
