using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// What the catalog offers for a set of medical diagnoses and a category: the standard set and everything linked to them,
/// asked by a care team member.
/// </summary>
public sealed class OfferTests(ApiFactory factory) : MedicalLinkTestBase(factory)
{
    private const string Offer = $"{Catalog}/offer";

    /// <summary>Two diagnoses of one category, and one of another.</summary>
    private sealed record Medical(Guid Category, Guid First, Guid Second, Guid OtherCategory, Guid Other);

    [Fact]
    public async Task TheOffer_IsTheStandardSet_AndEveryEntryLinkedToTheDiagnoses_TheirCategories_OrTheCategory_EachOnce()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Medical m = await MedicalAsync(layla);
        using HttpClient mohamed = await MohamedAsync();

        foreach (string kind in OfferedKinds)
        {
            Guid standard = await EntryAsync(layla, place, kind, "STANDARD");
            Guid both = await EntryAsync(layla, place, kind, "BOTH");
            await StandardAsync(layla, standard);
            await StandardAsync(layla, both);
            await LinkAsync(layla, $"{Diagnoses}/{m.First}", both);
            await LinkNewAsync($"{Diagnoses}/{m.First}", "FIRST");
            await LinkNewAsync($"{Diagnoses}/{m.Second}", "SECOND");
            await LinkNewAsync($"{Categories}/{m.Category}", "SHARED");
            await LinkNewAsync($"{Categories}/{m.OtherCategory}", "OF-OTHER");
            await EntryAsync(layla, place, kind, "NOWHERE");

            // The linked ones first, marked with a star; then those of the standard set only.
            string[] none = ["BOTH", "STANDARD"];
            Assert.Equal(none, await OfferAsync(mohamed, kind));
            Assert.Equal(["BOTH*", "FIRST*", "SHARED*", "STANDARD"], await OfferAsync(mohamed, kind, diagnoses: [m.First]));
            Assert.Equal(["SECOND*", "SHARED*", "BOTH", "STANDARD"], await OfferAsync(mohamed, kind, diagnoses: [m.Second]));
            Assert.Equal(["BOTH*", "FIRST*", "SECOND*", "SHARED*", "STANDARD"], await OfferAsync(mohamed, kind, diagnoses: [m.First, m.Second, m.First]));

            // The category given alone brings its own links, not those of its diagnoses.
            Assert.Equal(["SHARED*", "BOTH", "STANDARD"], await OfferAsync(mohamed, kind, m.Category));
            Assert.Equal(["BOTH*", "FIRST*", "OF-OTHER*", "SHARED*", "STANDARD"], await OfferAsync(mohamed, kind, m.OtherCategory, m.First));
            Assert.Equal(["OF-OTHER*", "BOTH", "STANDARD"], await OfferAsync(mohamed, kind, diagnoses: [m.Other]));

            async Task LinkNewAsync(string medical, string code) => await LinkAsync(layla, medical, await EntryAsync(layla, place, kind, code));
        }
    }

    [Fact]
    public async Task AnEntryLinkedToSeveralDiagnoses_IsOfferedOnce_WithWhatAStepShowsOfIt()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Medical m = await MedicalAsync(layla);
        using HttpClient mohamed = await MohamedAsync();

        // A session form is for one category or diagnosis, so it is never linked to several.
        foreach (string kind in OfferedKinds.Where(k => k != "session-forms"))
        {
            Guid entry = await EntryAsync(layla, place, kind, "ENTRY");
            foreach (string medical in new[] { $"{Diagnoses}/{m.First}", $"{Diagnoses}/{m.Second}", $"{Categories}/{m.OtherCategory}" })
            {
                await LinkAsync(layla, medical, entry);
            }

            JsonElement offered = Assert.Single((await GetAsync(mohamed, Url(kind, m.OtherCategory, m.First, m.Second, m.Other))).EnumerateArray());
            Assert.Equal(entry, Id(offered));
            Assert.Equal("Entry ENTRY", offered.GetProperty("nameEn").GetString());
            Assert.Equal("مدخل ENTRY", offered.GetProperty("nameAr").GetString());
            Assert.True(offered.GetProperty("isLinked").GetBoolean());
            JsonElement saved = await GetAsync(layla, $"{Catalog}/{kind}/{entry}");
            Assert.True(JsonElement.DeepEquals(saved.GetProperty("attributes"), offered.GetProperty("attributes")));
        }
    }

    [Fact]
    public async Task AnInactiveEntry_IsLeftOutOfTheOffer_LinkedOrStandard()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Medical m = await MedicalAsync(layla);
        using HttpClient mohamed = await MohamedAsync();

        foreach (string kind in OfferedKinds)
        {
            Guid linked = await EntryAsync(layla, place, kind, "LINKED");
            Guid standard = await EntryAsync(layla, place, kind, "STANDARD");
            await LinkAsync(layla, $"{Diagnoses}/{m.First}", linked);
            await StandardAsync(layla, standard);
            foreach ((Guid entry, string[] left) in new[] { (linked, new[] { "STANDARD" }), (standard, ["LINKED*"]) })
            {
                await SetStateAsync(layla, $"{Catalog}/{kind}/{entry}", false);
                Assert.Equal(left, await OfferAsync(mohamed, kind, diagnoses: [m.First]));
                await SetStateAsync(layla, $"{Catalog}/{kind}/{entry}", true);
                Assert.Equal(["LINKED*", "STANDARD"], await OfferAsync(mohamed, kind, diagnoses: [m.First]));
            }
        }

        // A skill item of an inactive skill area is not in use either.
        await SetStateAsync(layla, $"{SkillAreas}/{place.SkillArea}", false);
        Assert.Empty(await OfferAsync(mohamed, "skill-items", diagnoses: [m.First]));
    }

    [Fact]
    public async Task TheOffer_DependsOnTheDiagnosesAndTheCategoryOnly()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Medical m = await MedicalAsync(layla);
        await LinkAsync(layla, $"{Diagnoses}/{m.First}", place.Discipline);
        using HttpClient mohamed = await MohamedAsync();
        string asked = Url("disciplines", null, m.First);
        string offered = (await GetAsync(mohamed, asked)).GetRawText();

        // Whether the report is there is not asked for, and saying so changes nothing. Nor does who asks.
        foreach (string report in new[] { "hasReport=false", "hasReport=true", "missingReport=true" })
        {
            Assert.Equal(offered, (await GetAsync(mohamed, $"{asked}&{report}")).GetRawText());
        }

        Assert.Equal(offered, (await GetAsync(layla, asked)).GetRawText());

        // A diagnosis the school stopped recording still counts for the students who have it.
        await SetStateAsync(layla, $"{Diagnoses}/{m.First}", false);
        Assert.Equal(offered, (await GetAsync(mohamed, asked)).GetRawText());
    }

    [Fact]
    public async Task TheOffer_IsReadByTheStaff_AndRefusedToAGuardian()
    {
        using HttpClient guardian = await GuardianAsync();
        HttpClient[] readers = await ReadersAsync();
        foreach (string kind in OfferedKinds.Append("required-specializations"))
        {
            foreach (HttpClient reader in readers)
            {
                await GetAsync(reader, $"{Offer}/{kind}");
            }

            await SendAsync(guardian, HttpMethod.Get, $"{Offer}/{kind}", null, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task TheListsOutsideTheOffer_AreNotOffered_AndStayAsTheyAre()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient mohamed = await MohamedAsync();
        foreach (string list in new[] { "plan-types", "teaching-strategies", "assistive-tools", "support-levels", "medical-diagnoses", "unknown", "catalog.service" })
        {
            JsonElement refused = await SendAsync(mohamed, HttpMethod.Get, $"{Offer}/{list}", null, HttpStatusCode.NotFound);
            Assert.Equal("catalog.offer.kind_not_offered", refused.GetProperty("code").GetString());
        }

        Guid strategy = await CreateAsync(layla, Strategies, Named("STRATEGY"));
        Assert.Equal([strategy], (await GetAsync(mohamed, $"{Strategies}/lookup")).EnumerateArray().Select(Id));
    }

    [Fact]
    public async Task AnOfferForSomethingThatIsNoDiagnosisOrCategory_IsRefused_NotAnsweredShort()
    {
        using HttpClient layla = await LaylaAsync();
        Medical m = await MedicalAsync(layla);

        foreach (string kind in new[] { "disciplines", "required-specializations" })
        {
            foreach (string query in new[] { $"diagnoses={m.First}&diagnoses={m.Category}", $"diagnoses={Guid.CreateVersion7()}", $"category={m.First}", "diagnoses=autism" })
            {
                await SendAsync(layla, HttpMethod.Get, $"{Offer}/{kind}?{query}", null, HttpStatusCode.BadRequest);
            }
        }
    }

    [Fact]
    public async Task TheRequiredSpecializations_OfTheDiagnosesAndTheCategory_AreReadEachOnce()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Medical m = await MedicalAsync(layla);
        Guid shared = await RequireAsync($"{Categories}/{m.Category}", "SHARED");
        await LinkAsync(layla, $"{Categories}/{m.OtherCategory}", shared);
        Guid first = await RequireAsync($"{Diagnoses}/{m.First}", "FIRST");
        await LinkAsync(layla, $"{Diagnoses}/{m.Second}", first);
        await RequireAsync($"{Categories}/{m.OtherCategory}", "OTHER");
        await EntryAsync(layla, place, "specializations", "NOWHERE");
        using HttpClient mohamed = await MohamedAsync();

        Assert.Empty(await RequiredAsync(null));
        Assert.Equal(["FIRST", "SHARED"], await RequiredAsync(null, m.First, m.Second));
        Assert.Equal(["SHARED"], await RequiredAsync(m.Category));
        Assert.Equal(["FIRST", "OTHER", "SHARED"], await RequiredAsync(m.OtherCategory, m.First));

        await SetStateAsync(layla, $"{Specializations}/{first}", false);
        Assert.Equal(["SHARED"], await RequiredAsync(null, m.First, m.Second));

        async Task<Guid> RequireAsync(string medical, string code)
        {
            Guid specialization = await EntryAsync(layla, place, "specializations", code);
            await LinkAsync(layla, medical, specialization);
            return specialization;
        }

        async Task<string[]> RequiredAsync(Guid? category, params Guid[] diagnoses) =>
            Codes((await GetAsync(mohamed, Url("required-specializations", category, diagnoses))).EnumerateArray());
    }

    [Fact]
    public async Task TheSessionFormsThatFit_AreEveryFormTheOfferHas_TheDisciplinesForms_AndTheSharedDefault()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Medical m = await MedicalAsync(layla);
        Guid motor = await CreateAsync(layla, Disciplines, Named("MOTOR"));
        await LinkAsync(layla, $"{Categories}/{m.Category}", await EntryAsync(layla, place, "session-forms", "BY-CAT"));
        await LinkAsync(layla, $"{Diagnoses}/{m.First}", await EntryAsync(layla, place, "session-forms", "BY-DX"));
        await StandardAsync(layla, await EntryAsync(layla, place, "session-forms", "STANDARD"));
        await layla.PublishSessionFormAsync(await CreateAsync(layla, SessionForms, Named("MOTOR-FORM", attributes: new { discipline = motor })));
        using HttpClient mohamed = await MohamedAsync();

        // Asked by the diagnosis alone, the form of its category is there: the diagnosis inherits it.
        Assert.Equal(["BY-CAT*", "BY-DX*", "STANDARD"], await OfferAsync(mohamed, "session-forms", diagnoses: [m.First]));
        Assert.Equal(["BY-CAT", "BY-DX", "DEFAULT", "STANDARD"], await FittingAsync($"diagnoses={m.First}"));
        Assert.Equal(["BY-CAT", "DEFAULT", "STANDARD"], await FittingAsync($"diagnoses={m.Second}"));
        Assert.Equal(["BY-CAT", "DEFAULT", "MOTOR-FORM", "STANDARD"], await FittingAsync($"diagnoses={m.Second}&disciplines={motor}"));
        Assert.Equal(["DEFAULT", "STANDARD"], await FittingAsync(string.Empty));

        async Task<string[]> FittingAsync(string query) => Codes((await GetAsync(mohamed, $"{SessionForms}/fitting?{query}")).EnumerateArray());
    }

    private static async Task<Medical> MedicalAsync(HttpClient layla)
    {
        Guid category = await CategoryAsync(layla, "CAT");
        Guid other = await CategoryAsync(layla, "OTHER-CAT");
        return new(category, await DiagnosisAsync(layla, "FIRST", category), await DiagnosisAsync(layla, "SECOND", category),
            other, await DiagnosisAsync(layla, "OTHER", other));
    }

    private static Task<JsonElement> StandardAsync(HttpClient layla, Guid entry) =>
        SendAsync(layla, HttpMethod.Put, $"{Catalog}/standard-set/{entry}", null, HttpStatusCode.NoContent);

    private static string Url(string kind, Guid? category, params Guid[] diagnoses) =>
        $"{Offer}/{kind}?{string.Join('&', diagnoses.Select(d => $"diagnoses={d}").Concat(category is null ? [] : [$"category={category}"]))}";

    /// <summary>The codes in the order offered, with a star on those linked to a diagnosis or the category.</summary>
    private static async Task<string[]> OfferAsync(HttpClient client, string kind, Guid? category = null, params Guid[] diagnoses) =>
        [.. (await GetAsync(client, Url(kind, category, diagnoses))).EnumerateArray()
            .Select(e => e.GetProperty("code").GetString() + (e.GetProperty("isLinked").GetBoolean() ? "*" : string.Empty))];
}
