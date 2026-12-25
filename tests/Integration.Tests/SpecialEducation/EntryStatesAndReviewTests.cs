using System.Net;
using System.Text.Json;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Integration.Tests.Acceptance;
using Integration.Tests.EducationalFoundation;
using Integration.Tests.Students;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// The life every entry of the special education catalog has after it is saved: active or inactive, reviewed or not,
/// never deleted, every change audited. Layla is the Head Supervisor, the only catalog maintainer; Huda is a Supervisor
/// in Riyadh and Mohamed a specialist (a care team member).
/// </summary>
public sealed class EntryStatesAndReviewTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Supervisor = "branch_special_education_supervisor";
    private const string HeadSupervisor = "special_education_supervisor";
    private const string Catalog = "/api/v1/catalog";
    private const string Specializations = $"{Catalog}/specializations";
    private const string Categories = $"{Catalog}/medical-categories";
    private const string Diagnoses = $"{Catalog}/medical-diagnoses";
    private const string Disciplines = $"{Catalog}/disciplines";
    private const string Domains = $"{Catalog}/domains";
    private const string SkillAreas = $"{Catalog}/skill-areas";
    private const string SkillItems = $"{Catalog}/skill-items";
    private const string RatingMeanings = $"{Catalog}/rating-meanings";
    private const string Services = $"{Catalog}/services";
    private const string Accommodations = $"{Catalog}/accommodations";
    private const string Tools = $"{Catalog}/tools";
    private const string IepTemplates = $"{Catalog}/iep-templates";
    private const string Checklists = $"{Catalog}/checklists";
    private const string StandardSet = $"{Catalog}/standard-set";

    [Fact]
    public async Task AHeadSupervisor_DeactivatesAnEntry_AndReactivatesIt()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await CreateWorldAsync(layla);

        foreach ((string list, Guid id) in w.Entries)
        {
            JsonElement off = await PostAsync(layla, $"{list}/{id}/deactivate");
            Assert.False(off.GetProperty("isActive").GetBoolean());
            Assert.False((await ItemAsync(layla, list, id)).GetProperty("isActive").GetBoolean());
            Assert.Empty(await IdsAsync(layla, $"{list}?status=active"));
            Assert.Equal([id], await IdsAsync(layla, $"{list}?status=inactive"));

            JsonElement on = await PostAsync(layla, $"{list}/{id}/activate");
            Assert.True(on.GetProperty("isActive").GetBoolean());
            Assert.Equal([id], await IdsAsync(layla, $"{list}?status=active"));
        }
    }

    [Fact]
    public async Task AnEntryMadeByHand_IsUsableAtOnce_AndNeverGetsTheNotReviewedMark()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await CreateWorldAsync(layla);

        foreach ((string list, Guid id) in w.Entries)
        {
            // No draft and no approval: active, offered, and without a badge.
            Assert.Equal([id], await LookupAsync(layla, list));
            Assert.True((await ItemAsync(layla, list, id)).GetProperty("isReviewed").GetBoolean());
            Assert.Empty(await IdsAsync(layla, $"{list}?review=needed"));
        }

        await RenameAsync(layla, w, "Renamed");
        foreach ((string list, Guid id) in w.Entries)
        {
            Assert.Empty(await IdsAsync(layla, $"{list}?review=needed"));
            Assert.True(IsReviewed(await GetAsync(layla, $"{list}/{id}")));
        }
    }

    [Fact]
    public async Task ASeededEntry_IsNotReviewed_UntilAMaintainerMarksIt_WhateverItsState()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        foreach (string list in Kinds)
        {
            JsonElement[] seeded = await ItemsAsync(layla, list);
            Assert.NotEmpty(seeded);
            Assert.All(seeded, e => Assert.False(e.GetProperty("isReviewed").GetBoolean()));
            JsonElement entry = seeded.First(e => e.GetProperty("isActive").GetBoolean());
            string url = $"{list}/{Id(entry)}";
            bool hasState = HasState(list);

            // The state moves and the mark stays.
            if (hasState)
            {
                Assert.False(IsReviewed(await PostAsync(layla, $"{url}/deactivate")));
            }

            // The mark moves and the state stays.
            JsonElement reviewed = await PostAsync(layla, $"{url}/review");
            Assert.True(IsReviewed(reviewed));
            Assert.Equal("layla", reviewed.GetProperty("reviewedByName").GetString());
            Assert.Equal(!hasState, reviewed.GetProperty("isActive").GetBoolean());
            Assert.True((await ItemAsync(layla, list, Id(entry))).GetProperty("isReviewed").GetBoolean());
            Assert.True(IsReviewed(await GetAsync(layla, url)));
            Assert.Equal(await CountAsync(layla, list) - 1, await CountAsync(layla, $"{list}?review=needed"));

            JsonElement on = hasState ? await PostAsync(layla, $"{url}/activate") : await GetAsync(layla, url);
            Assert.True(IsReviewed(on));

            // Marking it again changes nothing, and neither does an edit: only a seed or a load gives the badge.
            Assert.Equal(on.GetProperty("reviewedAt").GetString(), (await PostAsync(layla, $"{url}/review")).GetProperty("reviewedAt").GetString());
            Assert.True(IsReviewed(await EditAsync(layla, url, "Checked and renamed")));
        }
    }

    [Fact]
    public async Task AnEditOfASeededEntry_DoesNotCountAsAReview()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        foreach (string list in Kinds)
        {
            Guid id = Id((await ItemsAsync(layla, list))[0]);
            Assert.False(IsReviewed(await EditAsync(layla, $"{list}/{id}", "Edited, not checked")));
        }
    }

    [Fact]
    public async Task EveryChange_IsAudited_WithWhoWhatAndWhen()
    {
        using HttpClient layla = await LaylaAsync();
        Guid laylaId = await Factory.UserIdAsync("layla@masara.test");
        DateTimeOffset start = Factory.Clock.GetUtcNow();
        World w = await CreateWorldAsync(layla);
        Guid motor = await CreateAsync(layla, Specializations, Entry("MOTOR"));

        foreach ((string list, Guid id) in w.Entries)
        {
            string url = $"{list}/{id}";
            JsonElement[] before = await HistoryAsync(layla, id);
            Assert.Equal("Create", before[^1].GetProperty("action").GetString());
            Assert.Equal((await GetAsync(layla, url)).GetProperty("code").GetString(), before[^1].GetProperty("newValues").GetProperty("Code").GetString());

            await EditAsync(layla, url, "Renamed");
            await EditAsync(layla, url, "Renamed", w.Specialization, motor);
            await EditAsync(layla, url, "Renamed", motor);
            await PostAsync(layla, $"{url}/deactivate");
            await PostAsync(layla, $"{url}/activate");

            // Saving the same content again, or asking for the state it has, is no change.
            await EditAsync(layla, url, "Renamed");
            await PostAsync(layla, $"{url}/activate");

            JsonElement[] rows = await HistoryAsync(layla, id);
            JsonElement[] changes = [.. rows.Take(rows.Length - before.Length).Reverse()];
            Assert.Equal(HasLinks(list) ? ["NameEn", "Links", "Links", "Status", "Status"] : ["NameEn", "Status", "Status"], changes.Select(Changed));
            Assert.Equal("Renamed", changes[0].GetProperty("newValues").GetProperty("NameEn").GetString());
            if (HasLinks(list))
            {
                Assert.DoesNotContain(motor.ToString(), Links(changes[1], "oldValues"), StringComparison.Ordinal);
                Assert.Contains(motor.ToString(), Links(changes[1], "newValues"), StringComparison.Ordinal);
                Assert.Contains(w.Specialization.ToString(), Links(changes[2], "oldValues"), StringComparison.Ordinal);
                Assert.DoesNotContain(w.Specialization.ToString(), Links(changes[2], "newValues"), StringComparison.Ordinal);
            }

            AssertMadeByLayla(rows, laylaId, start);
        }
    }

    [Fact]
    public async Task AChangeToTheStandardSet_IsAudited_WithWhoWhatAndWhen()
    {
        using HttpClient layla = await LaylaAsync();
        Guid laylaId = await Factory.UserIdAsync("layla@masara.test");
        DateTimeOffset start = Factory.Clock.GetUtcNow();
        World w = await CreateWorldAsync(layla);

        foreach (Guid id in new[] { w.Discipline, w.SkillItem, w.Service, w.Accommodation, w.Tool })
        {
            int before = (await HistoryAsync(layla, id)).Length;

            // Asking twice for the same is one change.
            foreach (HttpMethod method in new[] { HttpMethod.Put, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Delete })
            {
                await SchoolWorld.SendAsync(layla, method, $"{StandardSet}/{id}", null, HttpStatusCode.NoContent);
            }

            JsonElement[] rows = await ItemsAsync(layla, $"/api/v1/audit?entity=StandardSetEntry&entityId={id}");
            Assert.Equal(["Delete", "Create"], rows.Select(r => r.GetProperty("action").GetString()));
            Assert.Equal(id, rows[0].GetProperty("oldValues").GetProperty("DefinitionId").GetGuid());
            Assert.Equal(id, rows[1].GetProperty("newValues").GetProperty("DefinitionId").GetGuid());
            AssertMadeByLayla(rows, laylaId, start);

            // The entry itself did not change, and one read by its id gives both histories.
            Assert.Equal(before, (await HistoryAsync(layla, id)).Length);
            Assert.Equal(before + 2, (await ItemsAsync(layla, $"/api/v1/audit?module=catalog&entityId={id}")).Length);
        }
    }

    [Fact]
    public async Task ANewTextOfARatingMeaning_IsAudited_WithWhoWhatAndWhen()
    {
        using HttpClient layla = await LaylaAsync();
        Guid laylaId = await Factory.UserIdAsync("layla@masara.test");
        DateTimeOffset start = Factory.Clock.GetUtcNow();
        JsonElement meaning = (await ItemsAsync(layla, RatingMeanings))[0];
        int before = (await HistoryAsync(layla, Id(meaning))).Length;

        // As the screen sends it, without the numbers; the second time nothing changes.
        object text = new { nameAr = "نص جديد", nameEn = "New text" };
        await SchoolWorld.SendAsync(layla, HttpMethod.Put, $"{RatingMeanings}/{Id(meaning)}", text, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(layla, HttpMethod.Put, $"{RatingMeanings}/{Id(meaning)}", text, HttpStatusCode.OK);

        JsonElement[] rows = await HistoryAsync(layla, Id(meaning));
        Assert.Equal(before + 1, rows.Length);
        Assert.Equal("NameAr,NameEn", Changed(rows[0]));
        Assert.Equal(meaning.GetProperty("nameEn").GetString(), rows[0].GetProperty("oldValues").GetProperty("NameEn").GetString());
        Assert.Equal("New text", rows[0].GetProperty("newValues").GetProperty("NameEn").GetString());
        AssertMadeByLayla(rows[..1], laylaId, start);
    }

    [Fact]
    public async Task ASeededEntrysHistory_ShowsHowItCameToBe_AndWhoReviewedIt()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();

        foreach (string list in Kinds)
        {
            Guid id = Id((await ItemsAsync(layla, list))[0]);
            await PostAsync(layla, $"{list}/{id}/review");

            JsonElement[] rows = await HistoryAsync(layla, id);
            Assert.Equal(2, rows.Length);
            Assert.Equal("ReviewedAt,ReviewedBy", Changed(rows[0]));
            Assert.Equal("layla@masara.test", rows[0].GetProperty("userEmail").GetString());

            // Seeded by the platform, not by a person.
            Assert.Equal("Create", rows[1].GetProperty("action").GetString());
            Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("userEmail").ValueKind);
        }
    }

    [Fact]
    public async Task AHeadSupervisor_SeesWhatAnotherMaintainerChanged_AndCorrectsIt()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        World w = await CreateWorldAsync(layla);
        await CreateUserAsync(ahmed, "omar", HeadSupervisor);
        using HttpClient omar = await SignInNewUserAsync("omar");
        await RenameAsync(omar, w, "Wrong");

        // The catalog's part of the audit trail has the changes of every maintainer, whatever the entry.
        JsonElement[] all = await ItemsAsync(layla, "/api/v1/audit?module=catalog&entity=ReferenceDefinition");
        string[] byOmar = [.. all.Where(r => r.GetProperty("userEmail").GetString() == "omar@masara.test").Select(r => r.GetProperty("entityId").GetString()!)];
        Assert.Equal(w.Entries.Select(e => e.Id.ToString()).Order(), byOmar.Order());

        await RenameAsync(layla, w, "Corrected");
        foreach ((string list, Guid id) in w.Entries)
        {
            Assert.Equal("Corrected", (await GetAsync(omar, $"{list}/{id}")).GetProperty("nameEn").GetString());
            JsonElement[] rows = await HistoryAsync(omar, id);
            Assert.Equal(["layla@masara.test", "omar@masara.test"], rows.Take(2).Select(r => r.GetProperty("userEmail").GetString()));
            Assert.Equal("Wrong", rows[0].GetProperty("oldValues").GetProperty("NameEn").GetString());
            Assert.Equal("Corrected", rows[0].GetProperty("newValues").GetProperty("NameEn").GetString());
        }
    }

    [Fact]
    public async Task OnlyTheHeadSupervisor_ChangesTheStateOrTheMark()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        await CreateUserAsync(ahmed, "coordinator", "academic_coordinator", Riyadh);
        using HttpClient layla = await LaylaAsync();
        using HttpClient admin = await AdminAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient huda = await SignInNewUserAsync("huda", Riyadh);
        using HttpClient coordinator = await SignInNewUserAsync("coordinator", Riyadh);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        using HttpClient guardian = await GuardianAsync(ahmed);

        foreach (string list in Kinds)
        {
            Guid id = Id((await ItemsAsync(layla, list))[0]);
            foreach (HttpClient client in new[] { admin, ahmed, sara, coordinator, huda, mohamed, guardian })
            {
                foreach (string action in ActionsOf(list))
                {
                    await PostAsync(client, $"{list}/{id}/{action}", HttpStatusCode.Forbidden);
                }
            }

            JsonElement entry = await GetAsync(layla, $"{list}/{id}");
            Assert.True(entry.GetProperty("isActive").GetBoolean());
            Assert.False(IsReviewed(entry));
        }

        // The history is for the maintainer: a Supervisor and the care team do not open it.
        foreach (HttpClient client in new[] { huda, mohamed, guardian })
        {
            await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/audit?entity=ReferenceDefinition", null, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task EveryEntryKind_HasTheStateAndReviewActions_AndNoDelete()
    {
        using HttpClient layla = await LaylaAsync();
        using HttpClient ahmed = await AhmedAsync();
        DefinitionTypeSpec[] kinds = [.. CatalogDefinitions.Registry.All.Where(s => s.ManagePermission == CatalogPermissions.SpecialEducationManage)];
        Assert.Empty(Kinds.Except(kinds.Select(k => $"{Catalog}/{k.Segment}")));

        foreach (DefinitionTypeSpec kind in kinds)
        {
            string url = $"{Catalog}/{kind.Segment}/{Guid.CreateVersion7()}";
            foreach (string action in ActionsOf($"{Catalog}/{kind.Segment}"))
            {
                await PostAsync(layla, $"{url}/{action}", HttpStatusCode.NotFound);
                await PostAsync(ahmed, $"{url}/{action}", HttpStatusCode.Forbidden);
            }

            // An Age range nobody used is the one entry that is deleted.
            Assert.Equal(kind.Key == CatalogDefinitions.AgeRange, kind.HasDeleteRoute);
            await SchoolWorld.SendAsync(layla, HttpMethod.Delete, url, null, kind.HasDeleteRoute ? HttpStatusCode.NotFound : HttpStatusCode.MethodNotAllowed);
        }
    }

    [Fact]
    public async Task AnEntry_IsNeverDeleted_UsedOrNot()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await CreateWorldAsync(layla);
        Guid unused = await CreateAsync(layla, Categories, Entry("UNUSED"));

        // The category is used by its diagnosis; the diagnosis and the other category by nothing.
        foreach ((string list, Guid id) in w.Entries.Append((Categories, unused)))
        {
            foreach (string action in new[] { "deactivate", "activate" })
            {
                await PostAsync(layla, $"{list}/{id}/{action}");
                await SchoolWorld.SendAsync(layla, HttpMethod.Delete, $"{list}/{id}", null, HttpStatusCode.MethodNotAllowed);
                await GetAsync(layla, $"{list}/{id}");
            }
        }
    }

    [Fact]
    public async Task ADeactivatedEntry_IsNotOfferedForANewChoice_AndStaysReadableWithItsWordingAndLinks()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await CreateWorldAsync(layla);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

        foreach ((string list, Guid id) in w.Entries)
        {
            JsonElement before = await GetAsync(layla, $"{list}/{id}");
            await PostAsync(layla, $"{list}/{id}/deactivate");

            // Read as active only, or by a picker: gone. Named by a record that already uses it: there, with its names.
            Assert.Empty(await IdsAsync(mohamed, $"{list}?status=active"));
            Assert.Empty(await LookupAsync(mohamed, list));
            Assert.Empty(await LookupAsync(mohamed, list, $"?search={before.GetProperty("code").GetString()}"));
            JsonElement named = (await GetAsync(mohamed, $"{list}/lookup?ids={id}")).EnumerateArray().Single();
            JsonElement read = await GetAsync(mohamed, $"{list}/{id}");
            foreach (JsonElement seen in new[] { named, read })
            {
                Assert.False(seen.GetProperty("isActive").GetBoolean());
                Assert.Equal(before.GetProperty("nameAr").GetString(), seen.GetProperty("nameAr").GetString());
                Assert.Equal(before.GetProperty("nameEn").GetString(), seen.GetProperty("nameEn").GetString());
            }

            AssertSameContent(before, read);

            await PostAsync(layla, $"{list}/{id}/activate");
            Assert.Equal([id], await IdsAsync(mohamed, $"{list}?status=active"));
            Assert.Equal([id], await LookupAsync(mohamed, list));
            AssertSameContent(before, await GetAsync(layla, $"{list}/{id}"));
        }
    }

    [Fact]
    public async Task ADeactivatedCategory_TakesNoNewDiagnosis_AndItsDiagnosesAreNotOffered()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await CreateWorldAsync(layla);
        await PostAsync(layla, $"{Categories}/{w.Category}/deactivate");

        await SchoolWorld.SendAsync(layla, HttpMethod.Post, Diagnoses,
            new { code = "NEW", nameAr = "جديد", nameEn = "New", parentId = w.Category }, HttpStatusCode.BadRequest);
        Assert.Empty(await LookupAsync(layla, Diagnoses));

        // The diagnosis keeps its own state and its category, and is still edited.
        JsonElement diagnosis = await EditAsync(layla, $"{Diagnoses}/{w.Diagnosis}", "Edited");
        Assert.True(diagnosis.GetProperty("isActive").GetBoolean());
        Assert.False(diagnosis.GetProperty("isEffectivelyActive").GetBoolean());
        Assert.Equal(w.Category, diagnosis.GetProperty("parentId").GetGuid());

        await PostAsync(layla, $"{Categories}/{w.Category}/activate");
        Assert.Equal([w.Diagnosis], await LookupAsync(layla, Diagnoses));
    }

    [Fact]
    public async Task ANotReviewedEntry_IsLinkedOfferedAndPicked_LikeAReviewedOne()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient layla = await LaylaAsync();
        JsonElement category = (await ItemsAsync(layla, $"{Categories}?search=ASD")).Single();
        Assert.False(category.GetProperty("isReviewed").GetBoolean());

        // Offered, and picked as the category of a new diagnosis.
        Assert.Contains(Id(category), await LookupAsync(layla, Categories));
        Guid diagnosis = await CreateAsync(layla, Diagnoses, Diagnosis(Id(category), "By hand"));
        Assert.Contains(diagnosis, await LookupAsync(layla, Diagnoses));

        // Linked while it is not reviewed, and still not reviewed after.
        Guid speech = await CreateAsync(layla, Specializations, Entry("SPEECH"));
        JsonElement linked = await EditAsync(layla, $"{Categories}/{Id(category)}", "Linked", speech);
        Assert.Equal([speech], linked.GetProperty("links").GetProperty("requiredSpecializations").EnumerateArray().Select(Id));
        Assert.False(IsReviewed(linked));
        JsonElement seeded = (await ItemsAsync(layla, $"{Diagnoses}?status=active&review=needed&search=ASD")).Single();
        Assert.Contains(Id(seeded), await LookupAsync(layla, Diagnoses));
    }

    [Fact]
    public async Task ANewChoice_GetsTheNewWording()
    {
        using HttpClient layla = await LaylaAsync();
        World w = await CreateWorldAsync(layla);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

        await RenameAsync(layla, w, "New wording");
        foreach ((string list, Guid id) in w.Entries)
        {
            JsonElement offered = (await GetAsync(mohamed, $"{list}/lookup")).EnumerateArray().Single();
            Assert.Equal(id, Id(offered));
            Assert.Equal("New wording", offered.GetProperty("nameEn").GetString());
        }
    }

    [Fact]
    public async Task NoChange_NotifiesAnyone()
    {
        await StarterSeedTests.SeedStarterAsync(Factory);
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "huda", Supervisor, Riyadh);
        using HttpClient layla = await LaylaAsync();
        using HttpClient huda = await SignInNewUserAsync("huda", Riyadh);
        using HttpClient sara = await SaraAsync();
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        const string messages = "select count(*) from shared.outbox_messages";
        long queued = await Factory.ScalarAsync<long>(messages);

        foreach (string list in Kinds)
        {
            string url = $"{list}/{Id((await ItemsAsync(layla, list))[0])}";
            await PostAsync(layla, $"{url}/review");
            await EditAsync(layla, url, "Renamed");
            if (HasState(list))
            {
                await PostAsync(layla, $"{url}/deactivate");
                await PostAsync(layla, $"{url}/activate");
            }
        }

        Assert.Equal(queued, await Factory.ScalarAsync<long>(messages));
        await Factory.ProcessOutboxAsync();
        foreach (HttpClient client in new[] { ahmed, layla, huda, sara, mohamed })
        {
            Assert.Equal(0, (await GetAsync(client, "/api/v1/notifications/me")).GetProperty("page").GetProperty("totalCount").GetInt32());
        }
    }

    private static void AssertSameContent(JsonElement before, JsonElement after)
    {
        Assert.True(JsonElement.DeepEquals(before.GetProperty("attributes"), after.GetProperty("attributes")));
        Assert.True(JsonElement.DeepEquals(before.GetProperty("links"), after.GetProperty("links")));
        // Every link set is filled here, but for the Age ranges and the two a service shares with the plan types and the
        // assistive tools.
        Assert.All(after.GetProperty("links").EnumerateObject().Where(l => l.Name is not ("ageRanges" or "planTypes" or "assistiveTools")),
            l => Assert.NotEmpty(l.Value.EnumerateArray()));
        Assert.Equal(before.GetProperty("parentId").ToString(), after.GetProperty("parentId").ToString());
    }

    private void AssertMadeByLayla(JsonElement[] rows, Guid laylaId, DateTimeOffset start) => Assert.All(rows, r =>
    {
        Assert.Equal("layla@masara.test", r.GetProperty("userEmail").GetString());
        Assert.Equal(laylaId.ToString(), r.GetProperty("userId").GetString());
        Assert.InRange(r.GetProperty("timestamp").GetDateTimeOffset(), start, Factory.Clock.GetUtcNow());
    });

    /// <summary>The entry's rows of the platform's audit trail, newest first.</summary>
    private static Task<JsonElement[]> HistoryAsync(HttpClient client, Guid id) =>
        ItemsAsync(client, $"/api/v1/audit?entity=ReferenceDefinition&entityId={id}");

    private static string Changed(JsonElement row) =>
        string.Join(',', row.GetProperty("changedColumns").EnumerateArray().Select(c => c.GetString()).Order(StringComparer.Ordinal));

    private static string Links(JsonElement row, string values) => row.GetProperty(values).GetProperty("Links").GetString()!;

    /// <summary>The list of every entry kind there is, but for the Age ranges: none is seeded. A new kind is added here to get
    /// the shared tests.</summary>
    private static readonly string[] Kinds =
        [Categories, Diagnoses, Disciplines, Domains, SkillAreas, SkillItems, RatingMeanings, Services, Accommodations, Tools,
         $"{Catalog}/goals", $"{Catalog}/objectives", $"{Catalog}/session-forms", IepTemplates];

    /// <summary>The rating meanings are always active: the 0 to 10 scale has no missing part. So is the one seeded IEP
    /// template, the standard one.</summary>
    private static bool HasState(string list) => list is not (RatingMeanings or IepTemplates);

    private static string[] ActionsOf(string list) => list == RatingMeanings ? ["review"] : ["deactivate", "activate", "review"];

    private static bool HasLinks(string list) => list is Categories or Diagnoses;

    private static bool IsReviewed(JsonElement details) => details.GetProperty("reviewedAt").ValueKind != JsonValueKind.Null;

    /// <summary>What a picker offers for a new choice.</summary>
    private static async Task<Guid[]> LookupAsync(HttpClient client, string list, string query = "") =>
        [.. (await GetAsync(client, $"{list}/lookup{query}")).EnumerateArray().Select(Id)];

    /// <summary>Saves the entry as an edit form does: as it is, but for the English name and, when given, the required
    /// specializations.</summary>
    private static async Task<JsonElement> EditAsync(HttpClient client, string url, string nameEn, params Guid[] requiredSpecializations)
    {
        JsonElement entry = await GetAsync(client, url);
        return await SchoolWorld.SendAsync(client, HttpMethod.Put, url, new
        {
            nameAr = entry.GetProperty("nameAr").GetString(),
            nameEn,
            descriptionAr = entry.GetProperty("descriptionAr").GetString(),
            descriptionEn = entry.GetProperty("descriptionEn").GetString(),
            parentId = entry.GetProperty("parentId").Deserialize<Guid?>(),
            attributes = entry.GetProperty("attributes"),
            links = entry.GetProperty("links").EnumerateObject().ToDictionary(l => l.Name,
                l => l.Name == "requiredSpecializations" && requiredSpecializations.Length > 0 ? requiredSpecializations : [.. l.Value.EnumerateArray().Select(Id)]),
        }, HttpStatusCode.OK);
    }

    private static async Task RenameAsync(HttpClient client, World w, string nameEn)
    {
        foreach ((string list, Guid id) in w.Entries)
        {
            await EditAsync(client, $"{list}/{id}", nameEn);
        }
    }

    /// <summary>One saved entry of every kind that is made by hand: a category and a diagnosis under it, both requiring the
    /// one specialization and linked to an entry of every other kind, and a skill item with its discipline, domain and skill
    /// area. The checklist has no items: its own tests cover those.</summary>
    private sealed record World(
        Guid Specialization, Guid Category, Guid Diagnosis, Guid Discipline, Guid Domain, Guid SkillArea, Guid SkillItem,
        Guid Service, Guid Accommodation, Guid Tool, Guid Checklist)
    {
        public (string List, Guid Id)[] Entries =>
        [
            (Categories, Category), (Diagnoses, Diagnosis), (Disciplines, Discipline), (Domains, Domain), (SkillAreas, SkillArea), (SkillItems, SkillItem),
            (Services, Service), (Accommodations, Accommodation), (Tools, Tool), (Checklists, Checklist),
        ];
    }

    private static async Task<World> CreateWorldAsync(HttpClient layla)
    {
        Guid specialization = await CreateAsync(layla, Specializations, Entry("SPEECH"));
        Guid discipline = await CreateAsync(layla, Disciplines, Entry("DISC"));
        Guid service = await CreateAsync(layla, Services,
            new { code = "SERVICE", nameAr = "خدمة", nameEn = "Service", attributes = new { mode = "Both", sessionMinutes = 45, sessionsPerWeek = 2 } });
        Guid accommodation = await CreateAsync(layla, Accommodations,
            new { code = "ACCOM", nameAr = "تسهيل", nameEn = "Accommodation", attributes = new { type = "Tests" } });
        Guid tool = await CreateAsync(layla, Tools, new { code = "TOOL", nameAr = "اختبار", nameEn = "Test", attributes = new { discipline } });
        Guid domain = await CreateAsync(layla, Domains, Entry("DOM"));
        Guid area = await CreateAsync(layla, SkillAreas, new { code = "AREA", nameAr = "مجال", nameEn = "Area", parentId = domain });
        Guid item = await CreateAsync(layla, SkillItems,
            new { code = "ITEM", nameAr = "مهارة", nameEn = "Skill", parentId = area, attributes = new { type = "Rating", discipline } });
        var links = new
        {
            requiredSpecializations = new[] { specialization }, disciplines = new[] { discipline }, skillItems = new[] { item },
            services = new[] { service }, accommodations = new[] { accommodation }, tools = new[] { tool },
        };
        Guid category = await CreateAsync(layla, Categories, new { code = "CAT", nameAr = "فئة", nameEn = "Category", links });
        Guid diagnosis = await CreateAsync(layla, Diagnoses, Diagnosis(category, "Diagnosis", links));
        Guid checklist = await CreateAsync(layla, Checklists, new
        {
            code = "CHECK", nameAr = "قائمة", nameEn = "Checklist",
            attributes = new { discipline, masteryRule = new { percent = 80, sessions = 3, consecutive = true } },
        });
        return new(specialization, category, diagnosis, discipline, domain, area, item, service, accommodation, tool, checklist);
    }

    private static object Entry(string code) => new { code, nameAr = $"مدخل {code}", nameEn = $"Entry {code}" };

    private static object Diagnosis(Guid category, string name, object? links = null) => new
    {
        code = "DX", nameAr = "تشخيص", nameEn = name, parentId = category,
        attributes = new { icd10 = "F84.0", usesSeverity = true, subtypes = new[] { new { code = "ONE", nameAr = "أول", nameEn = "First" } } },
        links,
    };

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static async Task<Guid> CreateAsync(HttpClient client, string url, object body) =>
        Id(await SchoolWorld.SendAsync(client, HttpMethod.Post, url, body, HttpStatusCode.Created));

    private static Task<JsonElement> GetAsync(HttpClient client, string url) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    private static Task<JsonElement> PostAsync(HttpClient client, string url, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, url, null, expected);

    private static async Task<JsonElement[]> ItemsAsync(HttpClient client, string url) =>
        [.. (await GetAsync(client, $"{url}{(url.Contains('?', StringComparison.Ordinal) ? '&' : '?')}pageSize=100")).GetProperty("items").EnumerateArray()];

    private static async Task<int> CountAsync(HttpClient client, string url) => (await GetAsync(client, url)).GetProperty("totalCount").GetInt32();

    private static async Task<JsonElement> ItemAsync(HttpClient client, string list, Guid id) =>
        (await ItemsAsync(client, list)).Single(i => Id(i) == id);

    private static async Task<Guid[]> IdsAsync(HttpClient client, string url) => [.. (await ItemsAsync(client, url)).Select(Id)];

    private async Task<HttpClient> LaylaAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        return await SignInNewUserAsync("layla");
    }

    private async Task<HttpClient> GuardianAsync(HttpClient ahmed)
    {
        const string idNumber = "1700000081";
        await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), idNumber);
        string token = await Factory.Emails.WaitForTokenAsync($"g{idNumber}@parents.test");
        HttpClient guardian = Factory.CreateClient();
        await SchoolWorld.SendAsync(guardian, HttpMethod.Post, "/api/v1/identity/auth/reset-password",
            new { token, newPassword = NewPassword }, HttpStatusCode.NoContent);
        JsonElement login = await SchoolWorld.SendAsync(guardian, HttpMethod.Post, "/api/v1/identity/auth/login/phone",
            new { phone = "0580000081", password = NewPassword }, HttpStatusCode.OK);
        guardian.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
        return guardian;
    }
}
