using System.IO.Compression;
using System.Text;
using Catalog.Application.Features.Checklists.Loading;

namespace Catalog.UnitTests;

public sealed class XlsxTests
{
    private const string Namespace = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
    private const int MaxTextLength = 50;

    [Fact]
    public void WhatWasWritten_IsReadBack_WithItsRowNumbers()
    {
        byte[] file = Xlsx.Write(["First", "Second"], [["a", null], [null, null], [null, " b & <c> "]]);

        Assert.Equal(["1: 0=First 1=Second", "2: 0=a", "4: 1=b & <c> "], Rows(file));
    }

    [Fact]
    public void ADamagedFile_IsNoWorkbook()
    {
        byte[] good = Xlsx.Write(["First"], []);
        byte[][] damaged =
        [
            [], [1, 2, 3], Encoding.UTF8.GetBytes("section,item"), good[..(good.Length / 2)],
            Package("<worksheet"), Package("<sheetData/>", workbook: "<workbook/>"), Package(Sheet("""<row r="x"><c><v>1</v></c></row>""")),
            Package(Sheet("""<row r="1"><c r="1"><v>1</v></c></row>""")), Package(Sheet("""<row r="1"><c r="A1" t="s"><v>7</v></c></row>""")),
        ];

        Assert.All(damaged, file => AssertRefused(XlsxProblem.NotAWorkbook, file));
    }

    [Theory]
    [InlineData("<!DOCTYPE worksheet [<!ENTITY x \"text\">]>")]
    [InlineData("<!DOCTYPE worksheet [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]>")]
    [InlineData("<!DOCTYPE worksheet>")]
    public void AFileWithADtd_IsRefused_InAnyOfItsParts(string dtd)
    {
        string sheet = Sheet("""<row r="1"><c r="A1"><v>1</v></c></row>""");

        AssertRefused(XlsxProblem.NotAWorkbook, Package(dtd + sheet));
        AssertRefused(XlsxProblem.NotAWorkbook, Package(sheet, $"{dtd}<sst {Namespace}/>"));
        AssertRefused(XlsxProblem.NotAWorkbook, Package(sheet, workbook: dtd + Workbook));
        Assert.Equal(["1: 0=1"], Rows(Package(sheet)));
    }

    [Fact]
    public void APartThatIsTooLargeWhenUnpacked_IsRefused_HoweverSmallTheFileIs()
    {
        string blank = new(' ', 10_000_000);
        byte[] sheet = Package(Sheet(blank));
        byte[] texts = Package(Sheet(string.Empty), $"<sst {Namespace}>{blank}</sst>");

        Assert.True(sheet.Length < 100_000);
        AssertRefused(XlsxProblem.TooLarge, sheet);
        AssertRefused(XlsxProblem.TooLarge, texts);
    }

    [Fact]
    public void AFormattedText_IsReadAsOneText_WithoutItsReadingAid()
    {
        string texts = $"<sst {Namespace}><si><r><rPr><b/></rPr><t>Points</t></r><r><t xml:space=\"preserve\"> to a </t></r><r><rPr><i/></rPr><t>picture</t></r>"
            + "<rPh sb=\"0\" eb=\"1\"><t>aid</t></rPh></si></sst>";
        string rows = """<row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="inlineStr"><is><r><t>In</t></r><r><t>line</t></r></is></c><c r="C1" t="str"><f>A1&amp;B1</f><v>Result</v></c></row>""";

        Assert.Equal(["1: 0=Points to a picture 1=Inline 2=Result"], Rows(Package(Sheet(rows), texts)));
    }

    /// <summary>Excel turns "3-5" into a date and keeps the number of its day. The caller gets that number and refuses it as
    /// ages, and is not told a wrong "3-5".</summary>
    [Fact]
    public void ADate_IsReadAsTheNumberExcelKeeps() =>
        Assert.Equal(["1: 0=45723 1=45723.5"], Rows(Package(Sheet("""<row r="1"><c r="A1" s="3"><v>45723</v></c><c r="B1" s="3"><v>45723.5</v></c></row>"""))));

    [Fact]
    public void ACellFarToTheRight_IsKeptOnce_BesideTheColumnsAskedFor()
    {
        string rows = """<row r="3"><c r="B3"><v>1</v></c><c r="F3"><v>2</v></c><c r="XFD3"><v>3</v></c></row><row><c><v>4</v></c><c/><c><v>5</v></c></row>""";

        Assert.Equal(["3: 1=1 3=2", "4: 0=4 2=5"], Rows(Package(Sheet(rows))));
    }

    [Fact]
    public void ALongText_IsCut_AndStillTooLong()
    {
        string rows = $"""<row r="1"><c r="A1"><v>{new string('x', 5000)}</v></c><c r="B1"><v>{new string('y', MaxTextLength)}</v></c></row>""";

        IReadOnlyDictionary<int, string> cells = Assert.Single(Xlsx.Read(Package(Sheet(rows)), 10, 3, MaxTextLength).Rows).Cells;
        Assert.Equal(new string('x', MaxTextLength) + "…", cells[0]);
        Assert.Equal(new string('y', MaxTextLength), cells[1]);
    }

    [Fact]
    public void ReadingStops_AtTheNumberOfRowsAskedFor()
    {
        string rows = string.Concat(Enumerable.Range(1, 9).Select(i => $"""<row r="{i}"><c r="A{i}"><v>{i}</v></c></row>"""));

        Assert.Equal([1, 2, 3], Xlsx.Read(Package(Sheet(rows)), 3, 3, MaxTextLength).Rows.Select(r => r.Number));
    }

    private const string Workbook =
        $"<workbook {Namespace} xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"S\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>";

    private static string Sheet(string rows) => $"<worksheet {Namespace}><sheetData>{rows}</sheetData></worksheet>";

    private static string[] Rows(byte[] file)
    {
        (IReadOnlyList<XlsxRow> rows, XlsxProblem problem) = Xlsx.Read(file, 10, 3, MaxTextLength);
        Assert.Equal(XlsxProblem.None, problem);
        return [.. rows.Select(r => $"{r.Number}: {string.Join(' ', r.Cells.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}"))}")];
    }

    private static void AssertRefused(XlsxProblem expected, byte[] file)
    {
        (IReadOnlyList<XlsxRow> rows, XlsxProblem problem) = Xlsx.Read(file, 10, 3, MaxTextLength);
        Assert.Equal(expected, problem);
        Assert.Empty(rows);
    }

    private static byte[] Package(string sheet, string? texts = null, string workbook = Workbook)
    {
        using MemoryStream file = new();
        using (ZipArchive zip = new(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("xl/workbook.xml", workbook);
            Add("xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Target="worksheets/sheet1.xml"/></Relationships>
                """);
            Add("xl/worksheets/sheet1.xml", sheet);
            if (texts is not null)
            {
                Add("xl/sharedStrings.xml", texts);
            }

            void Add(string path, string xml)
            {
                using StreamWriter writer = new(zip.CreateEntry(path).Open());
                writer.Write(xml.Trim());
            }
        }

        return file.ToArray();
    }
}
