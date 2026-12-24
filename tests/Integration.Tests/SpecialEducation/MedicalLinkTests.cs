using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// The page of a medical category or diagnosis: its links by entry kind, what a diagnosis inherits from its category, and
/// adding and removing a link there.
/// </summary>
public sealed class MedicalLinkTests(ApiFactory factory) : MedicalLinkTestBase(factory)
{
    [Fact]
    public async Task AHeadSupervisor_LinksACategoryAndADiagnosis_ToEveryKind_AndRemovesTheLink()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        Guid diagnosis = await DiagnosisAsync(layla, "DX", category);
        using HttpClient mohamed = await MohamedAsync();

        foreach (string medical in new[] { $"{Categories}/{category}", $"{Diagnoses}/{diagnosis}" })
        {
            JsonElement empty = await GetAsync(mohamed, $"{medical}/links");
            Assert.Equal(LinkedKinds.Order(StringComparer.Ordinal),
                empty.GetProperty("kinds").EnumerateArray().Select(k => k.GetProperty("segment").GetString()).Order(StringComparer.Ordinal));
            foreach (string kind in LinkedKinds)
            {
                string code = $"{(medical.StartsWith(Categories, StringComparison.Ordinal) ? "C" : "D")}-{kind.ToUpperInvariant()}";
                Guid entry = await EntryAsync(layla, place, kind, code);

                // The answer is the page after the change, and asking twice changes nothing.
                Assert.Equal([code], Tab(await LinkAsync(layla, medical, entry), kind));
                Assert.Equal([code], Tab(await LinkAsync(layla, medical, entry), kind));
                Assert.Equal([code], await TabAsync(mohamed, medical, kind));

                Assert.Empty(Tab(await UnlinkAsync(layla, medical, entry), kind));
                Assert.Empty(Tab(await UnlinkAsync(layla, medical, entry), kind));
                Assert.Empty(await TabAsync(mohamed, medical, kind));

                // Only the link is gone.
                Assert.True((await GetAsync(layla, $"{Catalog}/{kind}/{entry}")).GetProperty("isEffectivelyActive").GetBoolean());
            }
        }
    }

    [Fact]
    public async Task NobodyElse_ChangesALink_AndAGuardianDoesNotEvenReadThem()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        string[] medicals = [$"{Categories}/{category}", $"{Diagnoses}/{await DiagnosisAsync(layla, "DX", category)}"];
        HttpClient[] readers = await ReadersAsync();
        using HttpClient guardian = await GuardianAsync();

        foreach (string kind in LinkedKinds)
        {
            foreach (string medical in medicals)
            {
                Guid linked = await EntryAsync(layla, place, kind, $"{(medical == medicals[0] ? "C" : "D")}-{kind.ToUpperInvariant()}");
                await LinkAsync(layla, medical, linked);
                string[] before = await TabAsync(layla, medical, kind);
                foreach (HttpClient client in readers.Append(guardian))
                {
                    await LinkAsync(client, medical, linked, HttpStatusCode.Forbidden);
                    await UnlinkAsync(client, medical, linked, HttpStatusCode.Forbidden);
                }

                foreach (HttpClient reader in readers)
                {
                    Assert.Equal(before, await TabAsync(reader, medical, kind));
                }

                await SendAsync(guardian, HttpMethod.Get, $"{medical}/links", null, HttpStatusCode.Forbidden);
            }
        }
    }

    [Fact]
    public async Task ALink_IsToAnActiveEntry_OfALinkedKind_ThatExists()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        string medical = $"{Categories}/{category}";

        await LinkAsync(layla, medical, Guid.CreateVersion7(), HttpStatusCode.NotFound);
        await LinkAsync(layla, $"{Categories}/{place.Discipline}", place.Discipline, HttpStatusCode.NotFound);
        await LinkAsync(layla, $"{Diagnoses}/{category}", place.Discipline, HttpStatusCode.NotFound);
        await SendAsync(layla, HttpMethod.Get, $"{Diagnoses}/{category}/links", null, HttpStatusCode.NotFound);

        // Neither the lists outside the offer nor a goal: an objective is found through its skill item.
        Guid strategy = await CreateAsync(layla, Strategies, Named("STRATEGY"));
        foreach (Guid other in new[] { strategy, place.Goal, place.Domain, category })
        {
            await LinkAsync(layla, medical, other, HttpStatusCode.BadRequest);
        }

        foreach (string kind in LinkedKinds)
        {
            Guid entry = await EntryAsync(layla, place, kind, $"X-{kind.ToUpperInvariant()}");
            await SetStateAsync(layla, $"{Catalog}/{kind}/{entry}", false);
            await LinkAsync(layla, medical, entry, HttpStatusCode.BadRequest);
            await SetStateAsync(layla, $"{Catalog}/{kind}/{entry}", true);
            await LinkAsync(layla, medical, entry);

            // A link made earlier stays when the entry is deactivated, and can still be removed.
            await SetStateAsync(layla, $"{Catalog}/{kind}/{entry}", false);
            Assert.Single(await TabAsync(layla, medical, kind));
            Assert.Empty(Tab(await UnlinkAsync(layla, medical, entry), kind));
        }
    }

    [Fact]
    public async Task ADiagnosis_HasEveryLinkOfItsCategory_MarkedAsInherited_AtOnce_AndLosesItWithTheCategory()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        string ofCategory = $"{Categories}/{category}";
        string first = $"{Diagnoses}/{await DiagnosisAsync(layla, "FIRST", category)}";
        string second = $"{Diagnoses}/{await DiagnosisAsync(layla, "SECOND", category)}";
        string elsewhere = $"{Diagnoses}/{await DiagnosisAsync(layla, "ELSEWHERE", await CategoryAsync(layla, "OTHER"))}";
        using HttpClient mohamed = await MohamedAsync();

        // The required specializations come the same way as the rest.
        foreach (string kind in LinkedKinds)
        {
            Guid shared = await EntryAsync(layla, place, kind, "A-SHARED");
            Guid own = await EntryAsync(layla, place, kind, "B-OWN");
            await LinkAsync(layla, ofCategory, shared);
            Assert.Equal(["A-SHARED*", "B-OWN"], Tab(await LinkAsync(layla, first, own), kind));

            Assert.Equal(["A-SHARED"], await TabAsync(mohamed, ofCategory, kind));
            Assert.Equal(["A-SHARED*", "B-OWN"], await TabAsync(mohamed, first, kind));
            Assert.Equal(["A-SHARED*"], await TabAsync(mohamed, second, kind));
            Assert.Empty(await TabAsync(mohamed, elsewhere, kind));

            // On the diagnosis there is no way to take it away or to add it again.
            JsonElement refused = await UnlinkAsync(layla, first, shared, HttpStatusCode.Conflict);
            Assert.Equal("catalog.medical_links.inherited", refused.GetProperty("code").GetString());
            Assert.Equal(["A-SHARED*", "B-OWN"], Tab(await LinkAsync(layla, first, shared), kind));

            await UnlinkAsync(layla, ofCategory, shared);
            Assert.Equal(["B-OWN"], await TabAsync(mohamed, first, kind));
            Assert.Empty(await TabAsync(mohamed, second, kind));
        }
    }

    [Fact]
    public async Task ADiagnosisSavedWithEmptyLinks_KeepsTheLinksOfItsCategory()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        string diagnosis = $"{Diagnoses}/{await DiagnosisAsync(layla, "DX", category)}";
        await LinkAsync(layla, $"{Categories}/{category}", place.Discipline);

        await SendAsync(layla, HttpMethod.Put, diagnosis,
            Named("DX", parentId: category, links: new { disciplines = Array.Empty<Guid>() }), HttpStatusCode.OK);

        Assert.Equal(["DISC*"], await TabAsync(layla, diagnosis, "disciplines"));
    }

    [Fact]
    public async Task ALinkADiagnosisHadBeforeItsCategory_IsThereOnce_AndIsItsOwnAgainWithoutTheCategorys()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        string diagnosis = $"{Diagnoses}/{await DiagnosisAsync(layla, "DX", category)}";

        await LinkAsync(layla, diagnosis, place.Discipline);
        await LinkAsync(layla, $"{Categories}/{category}", place.Discipline);
        Assert.Equal(["DISC*"], await TabAsync(layla, diagnosis, "disciplines"));

        await UnlinkAsync(layla, $"{Categories}/{category}", place.Discipline);
        Assert.Equal(["DISC"], await TabAsync(layla, diagnosis, "disciplines"));
    }

    [Fact]
    public async Task ASessionForm_AndThePageOfItsCategoryOrDiagnosis_ShowTheSameLink()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        Guid diagnosis = await DiagnosisAsync(layla, "DX", category);
        string ofCategory = $"{Categories}/{category}";
        string ofDiagnosis = $"{Diagnoses}/{diagnosis}";
        object[] questions = [new { text = new { ar = "هل هو هادئ؟", en = "Calm?" }, timing = "BeforeSession" }];
        Guid form = await CreateAsync(layla, SessionForms, Named("FORM", attributes: new { discipline = place.Discipline, questions }));
        string url = $"{SessionForms}/{form}";
        string before = Questions(await GetAsync(layla, url));

        // Linked on the page: the form names it, keeps its questions, and is found by it.
        await LinkAsync(layla, ofCategory, form);
        JsonElement read = await GetAsync(layla, url);
        Assert.Equal(category, Id(Assert.Single(read.GetProperty("references").GetProperty("category").EnumerateArray())));
        Assert.Equal(before, Questions(read));
        Assert.Equal(form, Id(Assert.Single(await ItemsAsync(layla, $"{SessionForms}?category={category}"))));

        // Changed on the form: the pages follow.
        await SendAsync(layla, HttpMethod.Put, url, Named("FORM", attributes: new { discipline = place.Discipline, diagnosis }), HttpStatusCode.OK);
        Assert.Empty(await TabAsync(layla, ofCategory, "session-forms"));
        Assert.Equal(["FORM"], await TabAsync(layla, ofDiagnosis, "session-forms"));

        // A form is for one category or diagnosis: it is not taken from the one it has.
        JsonElement refused = await LinkAsync(layla, ofCategory, form, HttpStatusCode.Conflict);
        Assert.Equal("catalog.medical_links.session_form_linked", refused.GetProperty("code").GetString());
        Assert.Equal("DX", refused.GetProperty("linkedTo").GetProperty("code").GetString());

        await UnlinkAsync(layla, ofDiagnosis, form);
        Assert.False((await GetAsync(layla, url)).GetProperty("references").TryGetProperty("diagnosis", out _));
        Assert.Equal(["FORM"], Tab(await LinkAsync(layla, ofCategory, form), "session-forms"));

        // The shared default form is for everyone.
        await LinkAsync(layla, ofCategory, Id(await GetAsync(layla, await SharedDefaultAsync(layla))), HttpStatusCode.BadRequest);

        static string Questions(JsonElement form) => form.GetProperty("attributes").GetProperty("questions").GetRawText();
    }

    [Fact]
    public async Task ALinkAddedOrRemovedOnThePage_IsAudited_OnTheEntryThatHoldsIt()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        Guid category = await CategoryAsync(layla, "CAT");
        Guid form = await EntryAsync(layla, place, "session-forms", "FORM");

        foreach ((Guid entry, Guid holder, string column) in new[] { (place.Discipline, category, "Links"), (form, form, "Attributes") })
        {
            await LinkAsync(layla, $"{Categories}/{category}", entry);
            await LinkAsync(layla, $"{Categories}/{category}", entry);
            await UnlinkAsync(layla, $"{Categories}/{category}", entry);

            JsonElement[] rows = await ItemsAsync(layla, $"/api/v1/audit?entity=ReferenceDefinition&entityId={holder}");
            Assert.Equal(["Update", "Update", "Create"], rows.Select(r => r.GetProperty("action").GetString()));
            Assert.All(rows[..2], r => Assert.Equal([column], Texts(r.GetProperty("changedColumns"))));
            Assert.All(rows[..2], r => Assert.Equal("layla@masara.test", r.GetProperty("userEmail").GetString()));
            string linked = (entry == form ? category : entry).ToString();
            Assert.Contains(linked, rows[1].GetProperty("newValues").GetProperty(column).GetString(), StringComparison.Ordinal);
            Assert.DoesNotContain(linked, rows[0].GetProperty("newValues").GetProperty(column).GetString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AnInactiveDiagnosis_IsLinkedToEveryKind_BeforeItIsActivated()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        string diagnosis = $"{Diagnoses}/{await DiagnosisAsync(layla, "DX", await CategoryAsync(layla, "CAT"))}";
        await SetStateAsync(layla, diagnosis, false);

        foreach (string kind in LinkedKinds)
        {
            Guid entry = await EntryAsync(layla, place, kind, $"X-{kind.ToUpperInvariant()}");
            Assert.Single(Tab(await LinkAsync(layla, diagnosis, entry), kind));
        }
    }
}
