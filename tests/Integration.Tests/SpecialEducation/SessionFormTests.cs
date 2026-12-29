using System.Net;
using System.Text.Json;
using Integration.Tests.EducationalFoundation;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// The catalog's session forms: the questions and required attachments the care team answers for each session, by
/// discipline, with one shared default form for everyone.
/// </summary>
public sealed class SessionFormTests(ApiFactory factory) : ObjectiveTestBase(factory)
{
    private const string Forms = $"{Catalog}/session-forms";
    private const string Categories = $"{Catalog}/medical-categories";
    private const string Diagnoses = $"{Catalog}/medical-diagnoses";

    [Fact]
    public async Task AHeadSupervisor_AddsAndEditsASessionForm_AndNobodyElseDoes()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await DisciplineAsync(layla, "SPEECH");

        // Neither questions nor required attachments yet: it is saved all the same.
        Guid form = await CreateAsync(layla, Forms, Form("FORM", new { discipline }));
        JsonElement edited = await SendAsync(layla, HttpMethod.Put, $"{Forms}/{form}", Form("FORM", new { discipline }, "Renamed"), HttpStatusCode.OK);
        Assert.Equal("Renamed FORM", edited.GetProperty("nameEn").GetString());
        JsonElement found = Assert.Single(await ItemsAsync(layla, $"{Forms}?search=renamed"));
        Assert.True(found.GetProperty("isEffectivelyActive").GetBoolean());
        Assert.True(found.GetProperty("isReviewed").GetBoolean());

        foreach (HttpClient reader in await ReadersAsync())
        {
            await GetAsync(reader, $"{Forms}/{form}");
            await SendAsync(reader, HttpMethod.Post, Forms, Form("NEW", new { discipline }), HttpStatusCode.Forbidden);
            await SendAsync(reader, HttpMethod.Put, $"{Forms}/{form}", Form("FORM", new { discipline }, "Changed"), HttpStatusCode.Forbidden);
        }

        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, Forms, null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Get, $"{Forms}/{form}", null, HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Post, Forms, Form("NEW", new { discipline }), HttpStatusCode.Forbidden);
        await SendAsync(guardian, HttpMethod.Put, $"{Forms}/{form}", Form("FORM", new { discipline }, "Changed"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ASessionForm_IsForOneDiscipline_AndMayNameOneCategoryOrOneDiagnosis()
    {
        using HttpClient layla = await LaylaAsync();
        Guid speech = await DisciplineAsync(layla, "SPEECH");
        Guid motor = await DisciplineAsync(layla, "MOTOR");
        Guid category = await CreateAsync(layla, Categories, Named("CAT"));
        Guid diagnosis = await CreateAsync(layla, Diagnoses, Named("DX", parentId: category));

        await CreateAsync(layla, Forms, Form("GENERAL", new { discipline = speech }));
        await CreateAsync(layla, Forms, Form("BY-CAT", new { discipline = speech, category }));
        Guid byDiagnosis = await CreateAsync(layla, Forms, Form("BY-DX", new { discipline = motor, diagnosis }));

        // Each discipline has its own forms, and more than one is not refused.
        Assert.Equal(["BY-CAT", "GENERAL"], Codes(await ItemsAsync(layla, $"{Forms}?discipline={speech}")));
        Assert.Equal(["BY-DX"], Codes(await ItemsAsync(layla, $"{Forms}?discipline={motor}")));
        Assert.Equal(["BY-CAT"], Codes(await ItemsAsync(layla, $"{Forms}?category={category}")));
        Assert.Equal(["BY-DX"], Codes(await ItemsAsync(layla, $"{Forms}?diagnosis={diagnosis}")));
        JsonElement references = (await GetAsync(layla, $"{Forms}/{byDiagnosis}")).GetProperty("references");
        Assert.Equal(["diagnosis:DX", "discipline:MOTOR"], references.EnumerateObject()
            .Select(r => $"{r.Name}:{Assert.Single(r.Value.EnumerateArray()).GetProperty("code").GetString()}").Order(StringComparer.Ordinal));

        await AssertInvalidAsync(layla, Forms, Form("NEW", new { discipline = speech, category, diagnosis }), "attributes.diagnosis");
        await AssertInvalidAsync(layla, Forms, Form("NEW", new { discipline = category }), "attributes.discipline");
        await AssertInvalidAsync(layla, Forms, Form("NEW", new { discipline = new[] { speech, motor } }), "attributes.discipline");
        await AssertInvalidAsync(layla, Forms, Form("NEW", new { discipline = speech, category = diagnosis }), "attributes.category");
        await AssertInvalidAsync(layla, Forms, Form("NEW", new { discipline = speech, diagnosis = category }), "attributes.diagnosis");

        // The second link can be taken away again.
        JsonElement cleared = await SendAsync(layla, HttpMethod.Put, $"{Forms}/{byDiagnosis}", Form("BY-DX", new { discipline = motor }), HttpStatusCode.OK);
        Assert.Equal(["discipline"], cleared.GetProperty("references").EnumerateObject().Select(r => r.Name));
    }

    [Fact]
    public async Task ThereIsOneSharedDefaultForm_FromTheFirstStart_ForNoDiscipline_AndNeverASecond()
    {
        // The starter seed is off here: the default form does not wait for it.
        using HttpClient layla = await LaylaAsync();
        JsonElement seeded = Assert.Single(await ItemsAsync(layla, Forms));
        string url = $"{Forms}/{Id(seeded)}";
        Assert.False(seeded.GetProperty("isReviewed").GetBoolean());
        Assert.True(seeded.GetProperty("isEffectivelyActive").GetBoolean());
        Assert.False(seeded.GetProperty("attributes").TryGetProperty("discipline", out _));
        Assert.Empty(Questions(seeded));
        Assert.Empty(Attachments(seeded));

        await AssertInvalidAsync(layla, Forms, Form("SECOND", new { }), "attributes.discipline");

        // It is edited like any other form, and stays the form for everyone.
        await SendAsync(layla, HttpMethod.Put, url, Form("DEFAULT", new { }, "Renamed"), HttpStatusCode.OK);
        Guid discipline = await DisciplineAsync(layla, "SPEECH");
        Guid category = await CreateAsync(layla, Categories, Named("CAT"));
        Guid diagnosis = await CreateAsync(layla, Diagnoses, Named("DX", parentId: category));
        foreach (object link in new object[] { new { discipline }, new { category }, new { diagnosis } })
        {
            await SendAsync(layla, HttpMethod.Put, url, Form("DEFAULT", link), HttpStatusCode.BadRequest);
        }

        // Nor does a form of a discipline become a second one, not even while the default is inactive.
        Guid form = await CreateAsync(layla, Forms, Form("FORM", new { discipline }));
        await SendAsync(layla, HttpMethod.Post, $"{url}/deactivate", null, HttpStatusCode.OK);
        await SendAsync(layla, HttpMethod.Put, $"{Forms}/{form}", Form("FORM", new { }), HttpStatusCode.BadRequest);
        await AssertInvalidAsync(layla, Forms, Form("SECOND", new { }), "attributes.discipline");
        await SendAsync(layla, HttpMethod.Post, $"{url}/activate", null, HttpStatusCode.OK);

        // Starting again brings the first text neither back nor in twice, and the starter seed adds no other form.
        await Factory.SeedAsync();
        await StarterSeedTests.SeedStarterAsync(Factory);
        Assert.Equal(["Form FORM", "Renamed DEFAULT"], (await ItemsAsync(layla, Forms)).Select(f => f.GetProperty("nameEn").GetString()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TheQuestionsOfAForm_AreAdded_Edited_Reordered_AndRemoved_AndReadInOrder()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await DisciplineAsync(layla, "SPEECH");
        Guid form = await CreateAsync(layla, Forms, Form("FORM", new { discipline }));
        Assert.Empty(Questions(await GetAsync(layla, $"{Forms}/{form}")));

        // Added, the required mark left out on the second.
        JsonElement[] added = await SaveQuestionsAsync(
            Question("Slept well?", "BeforeSession", required: true), new { text = Text("What helped?"), timing = "DuringOrAfterSession" });
        Assert.Equal(["Slept well? BeforeSession True", "What helped? DuringOrAfterSession False"], added.Select(Line));
        Assert.Equal("نص Slept well?", added[0].GetProperty("text").GetProperty("ar").GetString());
        (Guid slept, Guid helped) = (Id(added[0]), Id(added[1]));

        // Reordered with one added in between: a question sent with its id is the same question.
        JsonElement[] reordered = await SaveQuestionsAsync(added[1], Question("Calm?", "BeforeSession"), added[0]);
        Assert.Equal(["What helped?", "Calm?", "Slept well?"], reordered.Select(q => q.GetProperty("text").GetProperty("en").GetString()));
        Assert.Equal((helped, slept), (Id(reordered[0]), Id(reordered[2])));

        // Edited, and one removed.
        JsonElement[] edited = await SaveQuestionsAsync(Question("What helped most?", "BeforeSession", required: true, id: helped), reordered[1]);
        Assert.Equal(["What helped most? BeforeSession True", "Calm? BeforeSession False"], edited.Select(Line));
        Assert.Equal(helped, Id(edited[0]));

        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal(edited.Select(Line), Questions(await GetAsync(mohamed, $"{Forms}/{form}")).Select(Line));

        Assert.Empty(await SaveQuestionsAsync());

        async Task<JsonElement[]> SaveQuestionsAsync(params object[] questions)
        {
            await SendAsync(layla, HttpMethod.Put, $"{Forms}/{form}", Form("FORM", new { discipline, questions }), HttpStatusCode.OK);
            return Questions(await GetAsync(layla, $"{Forms}/{form}"));
        }
    }

    [Fact]
    public async Task AQuestion_NeedsItsText_AndOneOfTheTwoTimings()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await DisciplineAsync(layla, "SPEECH");
        const string before = "BeforeSession";
        var id = Guid.CreateVersion7();

        foreach ((object question, string field) in new (object, string)[]
                 {
                     (new { text = Text("Calm?") }, ".timing"),
                     (Question("Calm?", "AfterTheWeekend"), ".timing"),
                     (new { text = Text("Calm?"), timing = 1 }, ".timing"),
                     (new { timing = before }, ".text"),
                     (new { text = new { ar = "هل هو هادئ؟" }, timing = before }, ".text"),
                     (new { text = Text(new string('x', 2001)), timing = before }, ".text"),
                     (new { text = Text("Calm?"), timing = before, required = "yes" }, ".required"),
                     (new { id = "first", text = Text("Calm?"), timing = before }, ".id"),
                     (Question("Calm?", before, id: id), ".id"),
                     ("Calm?", string.Empty),
                 })
        {
            object[] questions = [Question("Slept well?", before, id: id), question];
            await AssertInvalidAsync(layla, Forms, Form("NEW", new { discipline, questions }), $"attributes.questions[1]{field}");
        }

        await AssertInvalidAsync(layla, Forms, Form("NEW", new { discipline, questions = "Calm?" }), "attributes.questions");
        Assert.Empty(await ItemsAsync(layla, $"{Forms}?discipline={discipline}"));
    }

    [Fact]
    public async Task TheRequiredAttachmentsOfAForm_AreAddedAndRemoved_EachOfOneOfTheFourFileKinds()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await DisciplineAsync(layla, "SPEECH");
        Guid form = await CreateAsync(layla, Forms, Form("FORM", new { discipline }));
        Assert.Empty(Attachments(await GetAsync(layla, $"{Forms}/{form}")));

        string[] kinds = ["Audio", "Video", "Photo", "ReportFile"];
        JsonElement[] added = await SaveAttachmentsAsync([.. kinds.Select(fileKind => new { fileKind })]);
        Assert.Equal(kinds, added.Select(a => a.GetProperty("fileKind").GetString()));

        JsonElement[] left = await SaveAttachmentsAsync(added[1], added[3]);
        Assert.Equal([Id(added[1]), Id(added[3])], left.Select(Id));
        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal(["Video", "ReportFile"], Attachments(await GetAsync(mohamed, $"{Forms}/{form}")).Select(a => a.GetProperty("fileKind").GetString()));

        foreach (object wrong in new object[] { new { fileKind = "Spreadsheet" }, new { }, new { fileKind = 1 } })
        {
            object[] requiredAttachments = [new { fileKind = "Audio" }, wrong];
            await AssertInvalidAsync(layla, Forms, Form("NEW", new { discipline, requiredAttachments }), "attributes.requiredAttachments[1].fileKind");
        }

        Assert.Empty(await SaveAttachmentsAsync());

        async Task<JsonElement[]> SaveAttachmentsAsync(params object[] requiredAttachments)
        {
            await SendAsync(layla, HttpMethod.Put, $"{Forms}/{form}", Form("FORM", new { discipline, requiredAttachments }), HttpStatusCode.OK);
            return Attachments(await GetAsync(layla, $"{Forms}/{form}"));
        }
    }

    [Fact]
    public async Task TheFormsThatFit_AreThoseOfTheCategory_TheDiagnoses_AndTheDisciplines_WithTheSharedDefault_EachOnce()
    {
        using HttpClient layla = await LaylaAsync();
        Guid speech = await DisciplineAsync(layla, "SPEECH");
        Guid motor = await DisciplineAsync(layla, "MOTOR");
        Guid social = await DisciplineAsync(layla, "SOCIAL");
        Guid category = await CreateAsync(layla, Categories, Named("CAT"));
        Guid other = await CreateAsync(layla, Categories, Named("OTHER"));
        Guid first = await CreateAsync(layla, Diagnoses, Named("FIRST", parentId: category));
        Guid second = await CreateAsync(layla, Diagnoses, Named("SECOND", parentId: category));
        Guid general = await PublishedAsync(layla, "SPEECH-ALL", new { discipline = speech });
        await PublishedAsync(layla, "SPEECH-1", new { discipline = speech, diagnosis = first });
        await PublishedAsync(layla, "SPEECH-CAT", new { discipline = speech, category });
        await PublishedAsync(layla, "MOTOR-2", new { discipline = motor, diagnosis = second });
        await PublishedAsync(layla, "SOCIAL-OTH", new { discipline = social, category = other });

        // Asked by a care team member: what they are offered, they can read.
        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal(["DEFAULT"], await FittingAsync(""));
        Assert.Equal(["DEFAULT", "SPEECH-CAT"], await FittingAsync($"category={category}"));
        // The diagnoses bring the form of their category too.
        Assert.Equal(["DEFAULT", "MOTOR-2", "SPEECH-1", "SPEECH-CAT"], await FittingAsync($"diagnoses={first}&diagnoses={second}"));
        Assert.Equal(["DEFAULT", "MOTOR-2", "SOCIAL-OTH"], await FittingAsync($"disciplines={motor}&disciplines={social}"));

        // Reached through its discipline and its diagnosis, a form is there once.
        string all = $"category={category}&diagnoses={first}&disciplines={speech}";
        Assert.Equal(["DEFAULT", "SPEECH-1", "SPEECH-ALL", "SPEECH-CAT"], await FittingAsync(all));

        await SendAsync(layla, HttpMethod.Post, $"{Forms}/{general}/deactivate", null, HttpStatusCode.OK);
        Assert.Equal(["DEFAULT", "SPEECH-1", "SPEECH-CAT"], await FittingAsync(all));
        await SendAsync(layla, HttpMethod.Post, $"{Forms}/{Id((await ItemsAsync(layla, $"{Forms}?search=DEFAULT")).Single())}/deactivate", null, HttpStatusCode.OK);
        Assert.Empty(await FittingAsync(""));

        await SendAsync(mohamed, HttpMethod.Get, $"{Forms}/fitting?diagnoses=autism", null, HttpStatusCode.BadRequest);
        using HttpClient guardian = await GuardianAsync();
        await SendAsync(guardian, HttpMethod.Get, $"{Forms}/fitting", null, HttpStatusCode.Forbidden);

        async Task<string[]> FittingAsync(string query) => Codes((await GetAsync(mohamed, $"{Forms}/fitting?{query}")).EnumerateArray());
    }

    [Fact]
    public async Task AFormThatFits_ComesWithItsLinks_ItsQuestionsInOrder_AndItsRequiredAttachments()
    {
        using HttpClient layla = await LaylaAsync();
        Guid discipline = await DisciplineAsync(layla, "SPEECH");
        Guid category = await CreateAsync(layla, Categories, Named("CAT"));
        Guid diagnosis = await CreateAsync(layla, Diagnoses, Named("DX", parentId: category));
        object[] questions = [Question("Slept well?", "BeforeSession", required: true), Question("What helped?", "DuringOrAfterSession")];
        object[] requiredAttachments = [new { fileKind = "Video" }, new { fileKind = "Photo" }];
        await PublishedAsync(layla, "BY-DX", new { discipline, diagnosis, questions, requiredAttachments });
        await PublishedAsync(layla, "BY-CAT", new { discipline, category });

        using HttpClient mohamed = await MohamedAsync();
        JsonElement[] forms = [.. (await GetAsync(mohamed, $"{Forms}/fitting?disciplines={discipline}")).EnumerateArray()];

        // The shared default form first, then by code.
        Assert.Equal(["DEFAULT", "BY-CAT", "BY-DX"], forms.Select(f => f.GetProperty("code").GetString()));
        Assert.Equal([true, false, false], forms.Select(f => f.GetProperty("isSharedDefault").GetBoolean()));
        Assert.Equal([false, true, true], forms.Select(f => f.GetProperty("isReviewed").GetBoolean()));
        Assert.Equal([null, "SPEECH", "SPEECH"], forms.Select(f => Code(f, "discipline")));
        Assert.Equal([null, "CAT", null], forms.Select(f => Code(f, "category")));
        Assert.Equal([null, null, "DX"], forms.Select(f => Code(f, "diagnosis")));

        Assert.Empty(forms[0].GetProperty("questions").EnumerateArray());
        Assert.Empty(forms[1].GetProperty("requiredAttachments").EnumerateArray());
        Assert.Equal(["Slept well? BeforeSession True", "What helped? DuringOrAfterSession False"], forms[2].GetProperty("questions").EnumerateArray().Select(Line));
        Assert.Equal(["Video", "Photo"], forms[2].GetProperty("requiredAttachments").EnumerateArray().Select(a => a.GetProperty("fileKind").GetString()));
        Assert.All(forms[2].GetProperty("questions").EnumerateArray().Concat(forms[2].GetProperty("requiredAttachments").EnumerateArray()), p => Assert.NotEqual(Guid.Empty, Id(p)));

        static string? Code(JsonElement form, string link) =>
            form.GetProperty(link) is { ValueKind: JsonValueKind.Object } entry ? entry.GetProperty("code").GetString() : null;
    }

    [Fact]
    public async Task AHeadSupervisor_MarksAFormAsStandard_AndItIsOnTheStandardSetPageUnderItsKind()
    {
        using HttpClient layla = await LaylaAsync();
        Guid form = await CreateAsync(layla, Forms, Form("FORM", new { discipline = await DisciplineAsync(layla, "SPEECH") }));
        string mark = $"{Catalog}/standard-set/{form}";
        using HttpClient mohamed = await MohamedAsync();
        Assert.Empty(await StandardAsync());

        await SendAsync(mohamed, HttpMethod.Put, mark, null, HttpStatusCode.Forbidden);
        await SendAsync(layla, HttpMethod.Put, mark, null, HttpStatusCode.NoContent);
        Assert.Equal(["FORM"], await StandardAsync());

        await SendAsync(layla, HttpMethod.Delete, mark, null, HttpStatusCode.NoContent);
        Assert.Empty(await StandardAsync());

        async Task<string[]> StandardAsync() => Codes((await GetAsync(mohamed, $"{Catalog}/standard-set")).GetProperty("kinds").EnumerateArray()
            .Single(k => k.GetProperty("segment").GetString() == "session-forms").GetProperty("entries").EnumerateArray());
    }

    private static JsonElement[] Attachments(JsonElement form) => [.. form.GetProperty("attributes").GetProperty("requiredAttachments").EnumerateArray()];

    private static JsonElement[] Questions(JsonElement form) => [.. form.GetProperty("attributes").GetProperty("questions").EnumerateArray()];

    private static string Line(JsonElement question) =>
        $"{question.GetProperty("text").GetProperty("en").GetString()} {question.GetProperty("timing").GetString()} {question.GetProperty("required").GetBoolean()}";

    private static object Text(string en) => new { ar = $"نص {en}", en };

    private static object Question(string en, string timing, bool required = false, Guid? id = null) => new { id, text = Text(en), timing, required };

    private static Task<Guid> DisciplineAsync(HttpClient layla, string code) => CreateAsync(layla, $"{Catalog}/disciplines", Named(code));

    private static async Task<Guid> PublishedAsync(HttpClient layla, string code, object attributes)
    {
        Guid form = await CreateAsync(layla, Forms, Form(code, attributes));
        await layla.PublishSessionFormAsync(form);
        return form;
    }

    private static object Form(string code, object attributes, string name = "Form") => Named(code, name, attributes: attributes);
}
