using System.Globalization;
using Catalog.Contracts.Checklists;

namespace Catalog.Application.Features.Checklists.Loading;

/// <summary>One row of the file: the trimmed text of each column that has one, by the names of <see cref="ChecklistFileColumns"/>.</summary>
internal sealed record ChecklistFileLine(int Row, IReadOnlyDictionary<string, string> Texts);

/// <param name="Lines">None when the file is not one to read at all; the problems then say why.</param>
internal sealed record ChecklistSheet(IReadOnlyList<ChecklistFileLine> Lines, IReadOnlyList<ChecklistFileProblem> Problems);

/// <summary>The one format a checklist is loaded from: a header row, then a row for each item.</summary>
internal static class ChecklistTemplate
{
    /// <summary>Of the longest text a row has, its home activity.</summary>
    public const int MaxTextLength = 2000;

    /// <summary>In the order of <see cref="ChecklistFileColumns.All"/>.</summary>
    private static readonly string[] Headers =
    [
        "القسم (عربي) / Section (Arabic)", "القسم (إنجليزي) / Section (English)", "الفئة العمرية بالأشهر / Age range (months)",
        "البند (عربي) / Item (Arabic)", "البند (إنجليزي) / Item (English)", "محور المهارات / Skill area",
        "الهدف العام (عربي) / Goal (Arabic)", "الهدف العام (إنجليزي) / Goal (English)", "الاستراتيجية / Strategy",
        "النشاط المنزلي (عربي) / Home activity (Arabic)", "النشاط المنزلي (إنجليزي) / Home activity (English)",
    ];

    public static byte[] Write(IEnumerable<IReadOnlyList<string?>> rows) => Xlsx.Write(Headers, rows);

    public static ChecklistSheet Read(byte[] file)
    {
        if (file.Length > LoadChecklistCommand.MaxBytes)
        {
            return TooLarge;
        }

        // One more than the header and the most items, to tell that there are too many.
        (IReadOnlyList<XlsxRow> rows, XlsxProblem problem) = Xlsx.Read(file, ChecklistItemWriter.MaxItems + 2, Headers.Length, MaxTextLength);
        if (problem != XlsxProblem.None)
        {
            return problem == XlsxProblem.TooLarge ? TooLarge : Unreadable("not_xlsx", "The file is not an .xlsx workbook, or it is damaged.");
        }

        XlsxRow? header = rows is [{ Number: 1 } first, ..] ? first : null;
        ChecklistFileProblem[] missing =
        [
            .. Headers.Index().Where(h => header is null || !header.Cells.TryGetValue(h.Index, out string? text) || FileText.Key(text) != FileText.Key(h.Item))
                .Select(h => new ChecklistFileProblem(1, ChecklistFileColumns.All[h.Index], "catalog.checklist_file.column_expected", $"The header of this column is \"{h.Item}\".")),
        ];
        if (missing.Length > 0)
        {
            return new ChecklistSheet([], missing);
        }

        ChecklistFileLine[] lines = [.. rows.Skip(1).Select(Line)];
        if (lines.Length is 0 or > ChecklistItemWriter.MaxItems)
        {
            return lines.Length == 0
                ? Unreadable("no_items", "The file has no items below its header.")
                : Unreadable("too_many_items", string.Create(CultureInfo.InvariantCulture, $"A checklist has at most {ChecklistItemWriter.MaxItems} items."));
        }

        // A column too many is told once, not again for each of its rows.
        IEnumerable<XlsxRow> outside = rows.Where(r => r.Cells.ContainsKey(Headers.Length));
        return new ChecklistSheet(lines,
        [
            .. (header!.Cells.ContainsKey(Headers.Length) ? [header] : outside).Select(r => new ChecklistFileProblem(
                r.Number, null, "catalog.checklist_file.outside_template", "There is text to the right of the last column of the template.")),
        ]);
    }

    private static ChecklistSheet TooLarge => Unreadable("too_large", "The file is too large for a checklist.");

    private static ChecklistSheet Unreadable(string code, string detail) =>
        new([], [new ChecklistFileProblem(null, null, $"catalog.checklist_file.{code}", detail)]);

    private static ChecklistFileLine Line(XlsxRow row) => new(row.Number, row.Cells.Where(c => c.Key < Headers.Length)
        .ToDictionary(c => ChecklistFileColumns.All[c.Key], c => c.Value.Trim(), StringComparer.Ordinal));
}

internal static class FileText
{
    /// <summary>What two texts have in common when they differ only in case, in spaces or in marks that cannot be seen,
    /// like the ones that set the direction of a text.</summary>
    public static string Key(string text) => string.Join(' ', Visible(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    public static string Visible(string text) => string.Concat(text.Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format));
}
