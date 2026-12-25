using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security;
using System.Text;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>Loading a checklist from a file the way the upload screen does: the file and the checklist's own fields in one
/// form, first for a preview and then, with the same file, to confirm it.</summary>
public abstract class ChecklistLoadTestBase(ApiFactory factory) : ChecklistTestBase(factory)
{
    protected const string Load = $"{Checklists}/load";

    protected internal static readonly string[] Header =
    [
        "القسم (عربي) / Section (Arabic)", "القسم (إنجليزي) / Section (English)", "الفئة العمرية بالأشهر / Age range (months)",
        "البند (عربي) / Item (Arabic)", "البند (إنجليزي) / Item (English)", "محور المهارات / Skill area",
        "الهدف العام (عربي) / Goal (Arabic)", "الهدف العام (إنجليزي) / Goal (English)", "الاستراتيجية / Strategy",
        "النشاط المنزلي (عربي) / Home activity (Arabic)", "النشاط المنزلي (إنجليزي) / Home activity (English)",
    ];

    /// <summary>One row of the file, right unless a test changes it.</summary>
    protected sealed record FileRow(string Item)
    {
        public string? ItemAr { get; init; } = $"بند {Item}";
        public string? ItemEn { get; init; } = Item;
        public string? SectionAr { get; init; } = "القسم أ";
        public string? SectionEn { get; init; } = "Section A";
        public string? Ages { get; init; } = "12-17";
        public string? SkillArea { get; init; } = "Entry AREA";
        public string? GoalAr { get; init; } = "يفهم";
        public string? GoalEn { get; init; } = "Understands";
        public string? Strategy { get; init; }
        public string? HomeAr { get; init; }
        public string? HomeEn { get; init; }

        public string?[] Cells => [SectionAr, SectionEn, Ages, ItemAr, ItemEn, SkillArea, GoalAr, GoalEn, Strategy, HomeAr, HomeEn];
    }

    protected static byte[] FileOf(params FileRow[] rows) => Workbook([Header, .. rows.Select(r => r.Cells)]);

    /// <summary>A workbook as Excel saves it: the texts in their own part, and a cell left out where it is empty. The first
    /// row is row 1.</summary>
    protected internal static byte[] Workbook(params string?[][] rows)
    {
        List<string> shared = [];
        StringBuilder sheet = new("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        for (int r = 0; r < rows.Length; r++)
        {
            sheet.Append(CultureInfo.InvariantCulture, $"<row r=\"{r + 1}\">");
            for (int c = 0; c < rows[r].Length; c++)
            {
                if (rows[r][c] is { } text)
                {
                    sheet.Append(CultureInfo.InvariantCulture, $"<c r=\"{(char)('A' + c)}{r + 1}\" t=\"s\"><v>{shared.Count}</v></c>");
                    shared.Add(text);
                }
            }

            sheet.Append("</row>");
        }

        sheet.Append("</sheetData></worksheet>");
        return Package(sheet.ToString(),
            $"<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">{string.Concat(shared.Select(s => $"<si><t xml:space=\"preserve\">{SecurityElement.Escape(s)}</t></si>"))}</sst>");
    }

    protected static byte[] Package(string sheet, string? sharedStrings = null)
    {
        using MemoryStream file = new();
        using (ZipArchive zip = new(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("xl/workbook.xml", """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Sheet1" sheetId="1" r:id="rId7"/></sheets></workbook>
                """);
            Add("xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId7" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>
                """);
            Add("xl/worksheets/sheet1.xml", sheet);
            if (sharedStrings is not null)
            {
                Add("xl/sharedStrings.xml", sharedStrings);
            }

            void Add(string path, string xml)
            {
                using StreamWriter writer = new(zip.CreateEntry(path).Open());
                writer.Write(xml.Trim());
            }
        }

        return file.ToArray();
    }

    /// <summary>What the maintainer fills in beside the file, as in the hand form.</summary>
    protected static object Fields(Place place, string name = "Speech checklist", object? masteryRule = null) => Checklist(place, name, null, masteryRule);

    protected static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string url, object? fields, byte[]? file, string? ifMatch = null)
    {
        using MultipartFormDataContent form = [];
        if (fields is not null)
        {
            form.Add(new StringContent(fields as string ?? JsonSerializer.Serialize(fields, JsonSerializerOptions.Web)), "checklist");
        }

        if (file is not null)
        {
            form.Add(new ByteArrayContent(file), "file", "checklist.xlsx");
        }

        using HttpRequestMessage request = new(HttpMethod.Post, TestApi.Url(url)) { Content = form };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(ifMatch));
        }

        return await client.SendAsync(request);
    }

    protected internal static async Task<JsonElement> UploadAsync(HttpClient client, string url, object? fields, byte[]? file, HttpStatusCode expected)
    {
        HttpResponseMessage response = await UploadAsync(client, url, fields, file);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonElement.Parse(text);
    }

    protected static Task<JsonElement> PreviewAsync(HttpClient client, object fields, byte[] file) =>
        UploadAsync(client, $"{Load}/preview", fields, file, HttpStatusCode.OK);

    protected static Task<JsonElement> ConfirmAsync(HttpClient client, object fields, byte[] file) =>
        UploadAsync(client, Load, fields, file, HttpStatusCode.Created);

    /// <summary>The errors or the notices, as "3 skillArea code".</summary>
    protected static string[] Lines(JsonElement preview, string list = "errors") =>
        [.. preview.GetProperty(list).EnumerateArray().Select(e => $"{e.GetProperty("row")} {e.GetProperty("column")} {e.GetProperty("code").GetString()}".Trim())];

    /// <summary>How many entries of each kind a load makes there are.</summary>
    protected static async Task<int[]> CountsAsync(HttpClient client, string filter = "")
    {
        List<int> counts = [];
        foreach (string list in new[] { Checklists, SkillItems, Goals, Objectives })
        {
            counts.Add((await GetAsync(client, $"{list}?{filter}")).GetProperty("totalCount").GetInt32());
        }

        return [.. counts];
    }
}
