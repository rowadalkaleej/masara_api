using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Catalog.Application.Features.Checklists.Loading;

/// <summary>A row with text in it. Its number is the one Excel shows; the cells are by column, from 0.</summary>
internal sealed record XlsxRow(int Number, IReadOnlyDictionary<int, string> Cells);

internal enum XlsxProblem
{
    None,
    NotAWorkbook,
    TooLarge,
}

/// <summary>
/// The first sheet of an .xlsx file as texts, and a workbook of one sheet. The file is untrusted: a DTD is refused, nothing
/// outside it is opened, and what is read of it, packed or not, is limited.
/// </summary>
internal static class Xlsx
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>Of one part of the file, unpacked.</summary>
    private const int MaxPartLength = 10_000_000;
    private const int MaxSharedTexts = 100_000;

    /// <summary>Reads at most <paramref name="maxRows"/> rows with text. Of the cells beside the first <paramref name="columns"/>
    /// columns only the first is kept, to tell that there is one. A text above <paramref name="maxTextLength"/> is cut there
    /// and ends in "…", so that it is still too long.</summary>
    public static (IReadOnlyList<XlsxRow> Rows, XlsxProblem Problem) Read(byte[] file, int maxRows, int columns, int maxTextLength)
    {
        try
        {
            using ZipArchive zip = new(new MemoryStream(file, writable: false), ZipArchiveMode.Read);
            if (zip.GetEntry("xl/workbook.xml") is not { } workbook || zip.GetEntry("xl/_rels/workbook.xml.rels") is not { } relationships)
            {
                return ([], XlsxProblem.NotAWorkbook);
            }

            if (zip.GetEntry(FirstSheet(workbook, relationships)) is not { } sheet)
            {
                return ([], XlsxProblem.NotAWorkbook);
            }

            ZipArchiveEntry? texts = zip.GetEntry("xl/sharedStrings.xml");
            if (sheet.Length > MaxPartLength || texts?.Length > MaxPartLength)
            {
                return ([], XlsxProblem.TooLarge);
            }

            return (Rows(sheet, texts is null ? [] : SharedTexts(texts, maxTextLength), maxRows, columns, maxTextLength), XlsxProblem.None);
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or NotSupportedException or EndOfStreamException)
        {
            return ([], XlsxProblem.NotAWorkbook);
        }
    }

    /// <summary>A sheet from right to left with these headers above its rows. Every column is text, so that Excel does not
    /// turn "3-5" into a date.</summary>
    public static byte[] Write(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        using MemoryStream file = new();
        using (ZipArchive zip = new(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>
                """);
            Add(zip, "_rels/.rels", $"""
                <Relationships xmlns="{PackageRelationships}"><Relationship Id="rId1" Type="{Relationships}/officeDocument" Target="xl/workbook.xml"/></Relationships>
                """);
            Add(zip, "xl/workbook.xml", $"""
                <workbook xmlns="{Main}" xmlns:r="{Relationships}"><bookViews><workbookView/></bookViews><sheets><sheet name="Checklist" sheetId="1" r:id="rId1"/></sheets></workbook>
                """);
            Add(zip, "xl/_rels/workbook.xml.rels", $"""
                <Relationships xmlns="{PackageRelationships}"><Relationship Id="rId1" Type="{Relationships}/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="{Relationships}/styles" Target="styles.xml"/></Relationships>
                """);

            // Style 1 is a text (number format 49), style 2 the same in bold.
            Add(zip, "xl/styles.xml", $"""
                <styleSheet xmlns="{Main}"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="3"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="49" fontId="1" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1"/></cellXfs></styleSheet>
                """);

            using Stream part = NewPart(zip, "xl/worksheets/sheet1.xml");
            using var sheet = XmlWriter.Create(part, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
            sheet.WriteStartElement("worksheet", Main);
            sheet.WriteRaw($"""<sheetViews><sheetView rightToLeft="1" workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols><col min="1" max="{headers.Count}" width="34" style="1" customWidth="1"/></cols>""");
            sheet.WriteStartElement("sheetData", Main);
            int number = 0;
            foreach (IReadOnlyList<string?> row in rows.Prepend(headers))
            {
                WriteRow(sheet, ++number, row);
            }

            sheet.WriteEndElement();
            sheet.WriteEndElement();
        }

        return file.ToArray();
    }

    private static void WriteRow(XmlWriter sheet, int number, IReadOnlyList<string?> cells)
    {
        sheet.WriteStartElement("row", Main);
        sheet.WriteAttributeString("r", number.ToString(CultureInfo.InvariantCulture));
        for (int c = 0; c < cells.Count; c++)
        {
            if (cells[c] is { Length: > 0 } text)
            {
                sheet.WriteStartElement("c", Main);
                sheet.WriteAttributeString("r", string.Create(CultureInfo.InvariantCulture, $"{(char)('A' + c)}{number}"));
                sheet.WriteAttributeString("s", number == 1 ? "2" : "1");
                sheet.WriteAttributeString("t", "inlineStr");
                sheet.WriteStartElement("is", Main);
                sheet.WriteElementString("t", Main, text);
                sheet.WriteEndElement();
                sheet.WriteEndElement();
            }
        }

        sheet.WriteEndElement();
    }

    private static void Add(ZipArchive zip, string path, string xml)
    {
        using Stream part = NewPart(zip, path);
        part.Write(Encoding.UTF8.GetBytes(xml.Trim()));
    }

    /// <summary>With a fixed date, so that the same content is the same file.</summary>
    private static Stream NewPart(ZipArchive zip, string path)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path);
        entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return entry.Open();
    }

    private static XmlReader Open(ZipArchiveEntry part) => XmlReader.Create(part.Open(), new XmlReaderSettings
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxPartLength, CloseInput = true,
    });

    private static string FirstSheet(ZipArchiveEntry workbook, ZipArchiveEntry relationships)
    {
        string? id = null;
        using (XmlReader reader = Open(workbook))
        {
            while (id is null && reader.Read())
            {
                if (IsElement(reader, "sheet"))
                {
                    id = reader.GetAttribute("id", Relationships) ?? reader.GetAttribute("r:id");
                }
            }
        }

        using (XmlReader reader = Open(relationships))
        {
            while (reader.Read())
            {
                if (IsElement(reader, "Relationship") && reader.GetAttribute("Id") == id && reader.GetAttribute("Target") is { } target)
                {
                    return target.StartsWith('/') ? target[1..] : $"xl/{target}";
                }
            }
        }

        throw new InvalidDataException("The workbook has no sheet.");
    }

    private static List<string> SharedTexts(ZipArchiveEntry part, int maxLength)
    {
        List<string> texts = [];
        using XmlReader reader = Open(part);
        while (reader.Read())
        {
            if (IsElement(reader, "si"))
            {
                if (texts.Count == MaxSharedTexts)
                {
                    throw new InvalidDataException("The workbook has too many texts.");
                }

                texts.Add(TextOf(reader, maxLength));
            }
        }

        return texts;
    }

    private static List<XlsxRow> Rows(ZipArchiveEntry part, List<string> shared, int maxRows, int columns, int maxLength)
    {
        List<XlsxRow> rows = [];
        Dictionary<int, string> cells = [];
        int number = 0;
        int column = -1;
        using XmlReader reader = Open(part);
        while (rows.Count < maxRows && reader.Read())
        {
            if (IsElement(reader, "row"))
            {
                number = reader.GetAttribute("r") is { } r ? Number(r) : number + 1;
                column = -1;
                cells = [];
            }
            else if (IsElement(reader, "c"))
            {
                column = reader.GetAttribute("r") is { } reference ? ColumnOf(reference) : column + 1;
                string? type = reader.GetAttribute("t");
                string text = TextOf(reader, maxLength);
                if (type == "s" && text.Length > 0)
                {
                    int index = Number(text);
                    text = index < shared.Count ? shared[index] : throw new InvalidDataException("A cell names a text the workbook does not have.");
                }

                if (!string.IsNullOrWhiteSpace(text))
                {
                    cells.TryAdd(Math.Min(column, columns), text);
                    if (cells.Count == 1)
                    {
                        rows.Add(new XlsxRow(number, cells));
                    }
                }
            }
        }

        // Reading stops at the first cell of the last row: that there is one is enough.
        return rows;
    }

    /// <summary>The text inside the element the reader is on, which it leaves at its end: the value of a cell, or the parts of
    /// a formatted text put together. Its formula and its reading aid are not part of it.</summary>
    private static string TextOf(XmlReader reader, int maxLength)
    {
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        StringBuilder text = new();
        int end = reader.Depth;
        int? passedOver = null;
        while (reader.Read() && reader.Depth > end)
        {
            if (passedOver is { } depth && reader.Depth > depth)
            {
                continue;
            }

            passedOver = reader is { NodeType: XmlNodeType.Element, LocalName: "rPh" or "f", IsEmptyElement: false } ? reader.Depth : null;
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace && text.Length <= maxLength)
            {
                string part = text.Length == 0 ? reader.Value.TrimStart() : reader.Value;
                int room = maxLength - text.Length;
                text.Append(part, 0, Math.Min(part.Length, room));
                if (part.AsSpan(Math.Min(part.Length, room)).ContainsAnyExcept(' ', '\n', '\t'))
                {
                    text.Append('…');
                }
            }
        }

        return text.ToString();
    }

    private static bool IsElement(XmlReader reader, string name) => reader.NodeType == XmlNodeType.Element && reader.LocalName == name;

    private static int Number(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : throw new InvalidDataException("Not a number.");

    /// <summary>"C12" is column 2.</summary>
    private static int ColumnOf(string reference)
    {
        int column = 0;
        int letters = 0;
        for (; letters < reference.Length && char.IsAsciiLetter(reference[letters]); letters++)
        {
            column = column * 26 + char.ToUpperInvariant(reference[letters]) - 'A' + 1;
        }

        return letters is >= 1 and <= 3 ? column - 1 : throw new InvalidDataException("Not a cell.");
    }
}
