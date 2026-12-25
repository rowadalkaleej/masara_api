using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>The upload of a checklist file: a preview of its rows with every error and notice, which saves nothing.</summary>
public sealed class ChecklistLoadPreviewTests(ApiFactory factory) : ChecklistLoadTestBase(factory)
{
    [Fact]
    public async Task AHeadSupervisor_UploadsAFile_AndSeesItsRows_WhileNothingIsSaved()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        await CreateAsync(ahmed, Strategies, Named("MODEL"));
        int[] before = await CountsAsync(layla);

        JsonElement preview = await PreviewAsync(layla, Fields(place), FileOf(
            new FileRow("Points") { Strategy = "entry model", HomeAr = "اقرأ معه", HomeEn = "Read together" },
            new FileRow("Waves") { SkillArea = "مدخل AREA", Ages = "٠ – ٢" }));

        Assert.True(preview.GetProperty("canConfirm").GetBoolean());
        Assert.Empty(Lines(preview));
        Assert.Empty(Lines(preview, "notices"));
        JsonElement[] rows = [.. preview.GetProperty("rows").EnumerateArray()];
        Assert.Equal([2, 3], rows.Select(r => r.GetProperty("row").GetInt32()));
        Assert.Equal(("بند Points", "Points"), (rows[0].GetProperty("item").GetProperty("ar").GetString(), rows[0].GetProperty("item").GetProperty("en").GetString()));
        Assert.Equal("Section A", rows[0].GetProperty("section").GetProperty("en").GetString());
        Assert.Equal((12, 17), (rows[0].GetProperty("ageFromMonths").GetInt32(), rows[0].GetProperty("ageToMonths").GetInt32()));
        Assert.Equal((0, 2), (rows[1].GetProperty("ageFromMonths").GetInt32(), rows[1].GetProperty("ageToMonths").GetInt32()));
        Assert.Equal([place.SkillArea, place.SkillArea], rows.Select(r => Id(r.GetProperty("skillArea"))));
        Assert.Equal("Understands", rows[0].GetProperty("goal").GetProperty("en").GetString());
        Assert.Equal("MODEL", rows[0].GetProperty("strategy").GetProperty("code").GetString());
        Assert.Equal("Read together", rows[0].GetProperty("homeActivity").GetProperty("en").GetString());

        Assert.Equal(before, await CountsAsync(layla));
        Assert.Empty(await ItemsAsync(layla, "/api/v1/audit?module=catalog&entity=ChecklistVersion"));
    }

    [Fact]
    public async Task OnlyTheHeadSupervisor_UploadsAFile_OrTakesTheTemplate()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        byte[] file = FileOf(new FileRow("Points"));
        Guid checklist = await CreateAsync(layla, Checklists, Fields(place, "Made by hand"));

        foreach (HttpClient refused in (HttpClient[])[.. await ReadersAsync(), await AdminAsync(), await GuardianAsync()])
        {
            foreach (string url in new[] { Load, $"{Load}/preview", $"{Checklists}/{checklist}/load", $"{Checklists}/{checklist}/load/preview" })
            {
                await UploadAsync(refused, url, Fields(place), file, HttpStatusCode.Forbidden);
            }

            await SendAsync(refused, HttpMethod.Get, $"{Checklists}/template", null, HttpStatusCode.Forbidden);
        }

        Assert.Equal([checklist], (await ItemsAsync(layla, Checklists)).Select(Id));
    }

    [Fact]
    public async Task EveryErrorIsListedWithItsRowAndColumn()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        await CreateAsync(layla, SkillAreas, Named("OLD", parentId: place.Domain));
        await SendAsync(layla, HttpMethod.Post, $"{SkillAreas}/{Id((await ItemsAsync(layla, $"{SkillAreas}?search=OLD")).Single())}/deactivate", null, HttpStatusCode.OK);
        await CreateAsync(layla, SkillItems, new
        {
            code = "KNOWN", nameAr = "معروف", nameEn = "Known", parentId = place.SkillArea, attributes = new { type = "Rating", discipline = place.Discipline },
        });
        int[] before = await CountsAsync(layla);
        FileRow good = new("Points");

        JsonElement preview = await PreviewAsync(layla, Fields(place), FileOf(
            good,
            good with { ItemAr = "ثان", ItemEn = "Second", SkillArea = "Nothing like it", Strategy = "Nothing like it", Ages = "a year" },
            good with { ItemAr = null, ItemEn = "Third" },
            good with { ItemAr = "رابع", ItemEn = "Fourth", SectionAr = " ", SectionEn = null, GoalAr = null, GoalEn = null },
            good with { ItemAr = "خامس", ItemEn = "Fifth", SkillArea = null },
            good with { ItemAr = "سادس", ItemEn = new string('x', 201), GoalAr = new string('س', 201), HomeEn = "Only English" },
            good with { ItemAr = "بند POINTS", ItemEn = "Seventh" },
            good with { ItemAr = "ثامن", ItemEn = "known" },
            good with { ItemAr = "تاسع", ItemEn = "Ninth", SkillArea = "OLD", Ages = "24-12" },
            good with { ItemAr = "عاشر", ItemEn = "Tenth", Ages = "45723" }));

        Assert.False(preview.GetProperty("canConfirm").GetBoolean());
        Assert.Equal(
        [
            "3 ageRange catalog.checklist_file.age_range_invalid", "3 skillArea catalog.checklist_file.skill_area_unknown", "3 strategy catalog.checklist_file.strategy_unknown",
            "4 itemAr validation.required",
            "5 sectionAr validation.required", "5 goalAr validation.required",
            "6 skillArea validation.required",
            "7 itemEn validation.too_long", "7 goalAr validation.too_long", "7 homeActivityAr validation.required",
            "8 itemAr catalog.checklist_file.duplicate_item",
            "9 itemAr catalog.skill_items.name_taken",
            "10 ageRange validation.out_of_range", "10 skillArea validation.reference_inactive",
            "11 ageRange catalog.checklist_file.age_range_invalid",
        ], Lines(preview));
        Assert.All(preview.GetProperty("errors").EnumerateArray(), e => Assert.NotEmpty(e.GetProperty("detail").GetString()!));

        // The rows are shown as they were read, the wrong ones too.
        Assert.Equal(10, preview.GetProperty("rows").GetArrayLength());
        Assert.Equal("Nothing like it", preview.GetProperty("rows")[1].GetProperty("skillAreaText").GetString());
        Assert.Equal(before, await CountsAsync(layla));

        // The catalog is never filled from a file with a skill area or a strategy it does not have.
        Assert.Equal(2, (await ItemsAsync(layla, SkillAreas)).Length);
        Assert.Empty(await ItemsAsync(ahmed, Strategies));
    }

    [Fact]
    public async Task WhereTheEnglishOrTheAgesAreEmpty_ANoticeSaysWhatHappens_AndTheFileCanBeConfirmed()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);

        JsonElement preview = await PreviewAsync(layla, Fields(place), FileOf(
            new FileRow("Points") { SectionEn = null, ItemEn = " ", GoalEn = null, HomeAr = "اقرأ معه" },
            new FileRow("Waves") { Ages = null, GoalAr = "يقلد", GoalEn = "Copies" }));

        Assert.True(preview.GetProperty("canConfirm").GetBoolean());
        Assert.Equal(
        [
            "2 sectionEn catalog.checklist_file.english_missing", "2 itemEn catalog.checklist_file.english_missing",
            "2 goalEn catalog.checklist_file.english_missing", "2 homeActivityEn catalog.checklist_file.english_missing",
            "3 ageRange catalog.checklist_file.no_age_range",
        ], Lines(preview, "notices"));
        JsonElement item = preview.GetProperty("rows")[0].GetProperty("item");
        Assert.Equal(("بند Points", "بند Points"), (item.GetProperty("ar").GetString(), item.GetProperty("en").GetString()));
    }

    [Fact]
    public async Task AFileThatDoesNotFollowTheTemplate_GivesAPreviewWithErrors()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        string?[] row = new FileRow("Points").Cells;

        // A column missing, renamed or added, and a cell beside the columns.
        Assert.Equal(["1 homeActivityEn catalog.checklist_file.column_expected"], await ErrorsAsync(Workbook(Header[..^1], row[..^1])));
        Assert.Equal(["1 skillArea catalog.checklist_file.column_expected"], await ErrorsAsync(Workbook([.. Header[..5], "Area", .. Header[6..]], row)));
        Assert.Equal(["1  catalog.checklist_file.outside_template"], await ErrorsAsync(Workbook([.. Header, "Level"], row)));
        Assert.Equal(["2  catalog.checklist_file.outside_template"], await ErrorsAsync(Workbook(Header, [.. row, "severe delay"])));
        Assert.Equal(["catalog.checklist_file.no_items"], await ErrorsAsync(Workbook(Header, [" ", null], [])));
        Assert.Equal(["catalog.checklist_file.too_many_items"], await ErrorsAsync(FileOf([.. Enumerable.Range(0, 501).Select(i => new FileRow($"Item {i}"))])));

        // Blank rows are passed over, and the row numbers stay the ones of the sheet.
        Assert.Equal(["4 itemAr validation.required"], await ErrorsAsync(Workbook(Header, row, [], new FileRow("Waves") { ItemAr = null }.Cells)));

        async Task<string[]> ErrorsAsync(byte[] file) => Lines(await PreviewAsync(layla, Fields(place), file));
    }

    [Fact]
    public async Task AFileThatIsNoWorkbook_OrAHostileOne_IsRefusedWithAClearError()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        const string ns = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
        string rows = $"<sheetData><row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>&x;</t></is></c></row></sheetData></worksheet>";
        string secret = Path.GetTempFileName();
        await File.WriteAllTextAsync(secret, "local secret");

        byte[][] unreadable =
        [
            [], Encoding.UTF8.GetBytes("section,item"), [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1], ZipOf(("readme.txt", "hello")),
            FileOf(new FileRow("Points"))[..200], Package("<worksheet"), Package($"<worksheet {ns}><sheetData><row r=\"1\"><c r=\"A1\" t=\"s\"><v>5</v></c></row></sheetData></worksheet>"),
            Package($"<!DOCTYPE worksheet [<!ENTITY x \"text\">]><worksheet {ns}>{rows}"),
            Package($"<!DOCTYPE worksheet [<!ENTITY x SYSTEM \"{new Uri(secret)}\">]><worksheet {ns}>{rows}"),
        ];
        foreach (byte[] file in unreadable)
        {
            JsonElement preview = await PreviewAsync(layla, Fields(place), file);
            Assert.Equal(["catalog.checklist_file.not_xlsx"], Lines(preview));
            Assert.False(preview.GetProperty("canConfirm").GetBoolean());
            Assert.DoesNotContain("local secret", preview.GetRawText(), StringComparison.Ordinal);
        }

        File.Delete(secret);

        // Small when packed and huge when opened, and one that is too large as it is.
        byte[] bomb = Package($"<worksheet {ns}><sheetData>{new string(' ', 60_000_000)}</sheetData></worksheet>");
        Assert.True(bomb.Length < 100_000);
        Assert.Equal(["catalog.checklist_file.too_large"], Lines(await PreviewAsync(layla, Fields(place), bomb)));
        Assert.Equal(["catalog.checklist_file.too_large"], Lines(await PreviewAsync(layla, Fields(place), new byte[2 * 1024 * 1024 + 1])));

        // A cell longer than any text the catalog keeps does not come back whole.
        JsonElement longCell = await PreviewAsync(layla, Fields(place), FileOf(new FileRow("Points") { HomeAr = new string('س', 30_000), HomeEn = "Read" }));
        Assert.Equal(["2 homeActivityAr validation.too_long"], Lines(longCell));
        Assert.True(longCell.GetRawText().Length < 20_000);

        static byte[] ZipOf(params (string Path, string Text)[] parts)
        {
            using MemoryStream file = new();
            using (ZipArchive zip = new(file, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach ((string path, string text) in parts)
                {
                    using StreamWriter writer = new(zip.CreateEntry(path).Open());
                    writer.Write(text);
                }
            }

            return file.ToArray();
        }
    }

    [Fact]
    public async Task TheUpload_NamesTheChecklist_ItsOneDiscipline_AndItsMasteryRule_LikeTheHandForm()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        byte[] file = FileOf(new FileRow("Points"));

        foreach ((object fields, string field) in new (object, string)[]
                 {
                     (new { code = "CHECK", nameEn = "New", attributes = new { discipline = place.Discipline, masteryRule = EightyInThree } }, "nameAr"),
                     (new { code = "?", nameAr = "جديد", nameEn = "New", attributes = new { discipline = place.Discipline, masteryRule = EightyInThree } }, "code"),
                     (Named("NEW", attributes: new { masteryRule = EightyInThree }), "attributes.discipline"),
                     (Named("NEW", attributes: new { discipline = place.Domain, masteryRule = EightyInThree }), "attributes.discipline"),
                     (Named("NEW", attributes: new { discipline = place.Discipline }), "attributes.masteryRule"),
                     (Named("NEW", attributes: new { discipline = place.Discipline, masteryRule = new { percent = 0, sessions = 3, consecutive = true } }), "attributes.masteryRule"),
                     ("{ not json", "checklist"),
                 })
        {
            foreach (string url in new[] { $"{Load}/preview", Load })
            {
                JsonElement refused = await UploadAsync(layla, url, fields, file, HttpStatusCode.BadRequest);
                Assert.Equal([field], refused.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()));
            }
        }

        foreach ((object? fields, byte[]? sent, string[] missing) in new (object?, byte[]?, string[])[]
                 {
                     (" ", null, ["checklist", "file"]), (null, file, ["checklist"]), (Fields(place), null, ["file"]),
                 })
        {
            JsonElement refused = await UploadAsync(layla, $"{Load}/preview", fields, sent, HttpStatusCode.BadRequest);
            Assert.Equal(missing, refused.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()));
        }

        Assert.Empty(await ItemsAsync(layla, Checklists));
    }

    [Fact]
    public async Task TheTemplate_IsAnEmptyFile_InTheFormatTheUploadReads()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        HttpResponseMessage response = await layla.GetAsync(TestApi.Url($"{Checklists}/template"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("checklist-template.xlsx", response.Content.Headers.ContentDisposition!.FileName);
        byte[] template = await response.Content.ReadAsByteArrayAsync();

        // Its columns are right and it has no rows yet.
        Assert.Equal(["catalog.checklist_file.no_items"], Lines(await PreviewAsync(layla, Fields(place), template)));

        // Filled in, it is read.
        using MemoryStream file = new();
        file.Write(template);
        using (ZipArchive zip = new(file, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            using StreamReader reader = new(sheet.Open());
            string xml = await reader.ReadToEndAsync();
            reader.Close();
            string cells = string.Concat(new FileRow("Points").Cells.Select((c, i) => c is null ? "" : $"<c r=\"{(char)('A' + i)}2\" t=\"inlineStr\"><is><t>{c}</t></is></c>"));
            sheet.Delete();
            using StreamWriter writer = new(zip.CreateEntry("xl/worksheets/sheet1.xml").Open());
            await writer.WriteAsync(xml.Replace("</sheetData>", $"<row r=\"2\">{cells}</row></sheetData>", StringComparison.Ordinal));
        }

        JsonElement preview = await PreviewAsync(layla, Fields(place), file.ToArray());
        Assert.Empty(Lines(preview));
        Assert.Equal("Points", Assert.Single(preview.GetProperty("rows").EnumerateArray()).GetProperty("item").GetProperty("en").GetString());
    }
}
