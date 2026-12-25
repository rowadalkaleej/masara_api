using System.Globalization;
using System.Text.RegularExpressions;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Columns = Catalog.Contracts.Checklists.ChecklistFileColumns;

namespace Catalog.Application.Features.Checklists.Loading;

/// <summary>What is wrong with a file, and what is only worth knowing.</summary>
internal sealed class ChecklistFileProblems(IEnumerable<ChecklistFileProblem> found)
{
    private readonly List<ChecklistFileProblem> errors = [.. found];
    private readonly List<ChecklistFileProblem> notices = [];

    public bool HasErrors => errors.Count > 0;

    public void Error(int row, string column, string code, string detail) => errors.Add(new(row, column, code, detail));

    public void Notice(int row, string column, string code, string detail) => notices.Add(new(row, column, code, detail));

    public void EnglishMissing(int row, string column) =>
        Notice(row, column, "catalog.checklist_file.english_missing", "The Arabic text is used for the English one too.");

    /// <summary>Unless the row has an error about the same thing, in one language or the other.</summary>
    public void ErrorOnce(int row, string column, string code, string detail)
    {
        if (!errors.Exists(e => e.Row == row && e.Column is { } other && Subject(other) == Subject(column)))
        {
            Error(row, column, code, detail);
        }
    }

    public ChecklistLoadPreview Preview(IReadOnlyList<ChecklistFileRow> rows) => new(rows, Sorted(errors), Sorted(notices));

    private static string Subject(string column) => column.EndsWith("Ar", StringComparison.Ordinal) || column.EndsWith("En", StringComparison.Ordinal) ? column[..^2] : column;

    private static ChecklistFileProblem[] Sorted(List<ChecklistFileProblem> problems)
    {
        List<string> columns = [.. Columns.All];
        return [.. problems.OrderBy(p => p.Row).ThenBy(p => p.Column is { } column ? columns.IndexOf(column) : -1)];
    }
}

/// <summary>Reads the rows of a file as a maintainer means them: ages as numbers, a skill area and a strategy as entries of
/// the catalog. It never adds one. What the forms check too is left to the engine, except where a row that is wrong in one
/// place would hide what is wrong in another.</summary>
internal sealed partial class ChecklistFileCheck
{
    private readonly ReferenceDefinition[] entries;
    private readonly IReadOnlyDictionary<Guid, bool> active;
    private readonly HashSet<(Guid SkillArea, string Language, string Name)> names = [];

    private ChecklistFileCheck(ReferenceDefinition[] entries, IReadOnlyDictionary<Guid, bool> active) => (this.entries, this.active) = (entries, active);

    public static async Task<ChecklistFileCheck> CreateAsync(CatalogDbContext db, CancellationToken ct)
    {
        ReferenceDefinition[] entries = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.SkillArea || d.Type == CatalogDefinitions.TeachingStrategy).ToArrayAsync(ct);
        return new ChecklistFileCheck(entries, await EffectiveStatus.ComputeAsync(db.Definitions, entries, ct));
    }

    public ChecklistFileRow Read(ChecklistFileLine line, ChecklistFileProblems problems)
    {
        LocalizedText? section = Text(line, Columns.SectionAr, Columns.SectionEn, ChecklistItemWriter.MaxSectionLength, required: true, problems);
        (int? from, int? to) = Ages(line, problems);
        LocalizedText? item = Text(line, Columns.ItemAr, Columns.ItemEn, ReferenceDefinition.NameMaxLength, required: true, problems);
        string? areaText = line.Texts.GetValueOrDefault(Columns.SkillArea);
        EntryName? area = Entry(CatalogDefinitions.SkillArea, areaText, line.Row, Columns.SkillArea, "catalog.checklist_file.skill_area_unknown",
            "The catalog has no skill area with this name or code.", problems);
        if (areaText is null)
        {
            problems.Error(line.Row, Columns.SkillArea, "validation.required", "This field is required.");
        }

        if (area is not null && item is not null)
        {
            CheckIsNew(area.Id, item, line.Row, problems);
        }

        string? strategyText = line.Texts.GetValueOrDefault(Columns.Strategy);
        return new ChecklistFileRow(
            line.Row, section, line.Texts.GetValueOrDefault(Columns.AgeRange), from, to, item, areaText, area,
            Text(line, Columns.GoalAr, Columns.GoalEn, ReferenceDefinition.NameMaxLength, required: true, problems, completed: true),
            strategyText,
            Entry(CatalogDefinitions.TeachingStrategy, strategyText, line.Row, Columns.Strategy, "catalog.checklist_file.strategy_unknown",
                "The catalog has no teaching strategy with this name or code.", problems),
            Text(line, Columns.HomeActivityAr, Columns.HomeActivityEn, ChecklistTemplate.MaxTextLength, required: false, problems));
    }

    /// <param name="completed">A missing English text is left out here: <see cref="ChecklistFileGoals"/> looks for it.</param>
    private static LocalizedText? Text(
        ChecklistFileLine line, string arabic, string english, int maxLength, bool required, ChecklistFileProblems problems, bool completed = false)
    {
        string? ar = line.Texts.GetValueOrDefault(arabic);
        string? en = line.Texts.GetValueOrDefault(english);
        foreach ((string column, string? text) in new[] { (arabic, ar), (english, en) })
        {
            if (text?.Length > maxLength)
            {
                problems.Error(line.Row, column, "validation.too_long", string.Create(CultureInfo.InvariantCulture, $"At most {maxLength} characters."));
            }
        }

        if (ar is null)
        {
            if (required || en is not null)
            {
                problems.Error(line.Row, arabic, "validation.required", "This field is required.");
            }

            return en is null ? null : new LocalizedText(null, en);
        }

        if (en is not null || completed)
        {
            return new LocalizedText(ar, en);
        }

        problems.EnglishMissing(line.Row, english);
        return new LocalizedText(ar, ar);
    }

    private static (int? From, int? To) Ages(ChecklistFileLine line, ChecklistFileProblems problems)
    {
        if (!line.Texts.TryGetValue(Columns.AgeRange, out string? text))
        {
            problems.Notice(line.Row, Columns.AgeRange, "catalog.checklist_file.no_age_range", "The item is for every age.");
            return (null, null);
        }

        if (AgeRange().Match(FileText.Visible(text)) is not { Success: true } range)
        {
            problems.Error(line.Row, Columns.AgeRange, "catalog.checklist_file.age_range_invalid",
                "Write the first and the last month as text, like 12-17. Excel turns some ranges into a date unless the cell is formatted as text.");
            return (null, null);
        }

        (int from, int to) = (Number(range.Groups[1].Value), Number(range.Groups[2].Value));
        if (from > to || to > CatalogDefinitions.MaxAgeMonths)
        {
            problems.Error(line.Row, Columns.AgeRange, "validation.out_of_range",
                string.Create(CultureInfo.InvariantCulture, $"From the lower month to the higher, at most {CatalogDefinitions.MaxAgeMonths}."));
        }

        return (from, to);

        // In the digits of either language.
        static int Number(string digits) => digits.Aggregate(0, (n, d) => n * 10 + CharUnicodeInfo.GetDecimalDigitValue(d));
    }

    [GeneratedRegex(@"^\s*(\d{1,4})\s*[-\u2010-\u2015\u2212]\s*(\d{1,4})\s*$")]
    private static partial Regex AgeRange();

    /// <summary>The entry with this code or, when none has it, with this name in Arabic or English.</summary>
    private EntryName? Entry(string type, string? text, int row, string column, string unknownCode, string unknown, ChecklistFileProblems problems)
    {
        if (text is null)
        {
            return null;
        }

        string key = FileText.Key(text);
        ReferenceDefinition[] found = [.. entries.Where(e => e.Type == type && FileText.Key(e.Code) == key)];
        if (found.Length == 0)
        {
            found = [.. entries.Where(e => e.Type == type && (FileText.Key(e.NameAr) == key || FileText.Key(e.NameEn) == key))];
        }

        switch (found.Where(e => active[e.Id]).ToArray())
        {
            case [var one]:
                return new EntryName(one.Id, one.Code, one.NameAr, one.NameEn);
            case []:
                problems.Error(row, column, found.Length == 0 ? unknownCode : "validation.reference_inactive", found.Length == 0 ? unknown : "It is inactive in the catalog.");
                return null;
            default:
                problems.Error(row, column, "catalog.checklist_file.ambiguous", "The catalog has more than one with this name. Write its code.");
                return null;
        }
    }

    private void CheckIsNew(Guid skillArea, LocalizedText item, int row, ChecklistFileProblems problems)
    {
        bool isNew = true;
        foreach ((string language, string? name) in new[] { ("ar", item.Ar), ("en", item.En) })
        {
            isNew &= name is null || names.Add((skillArea, language, FileText.Key(name)));
        }

        if (!isNew)
        {
            problems.Error(row, Columns.ItemAr, "catalog.checklist_file.duplicate_item", "A row above has the same item in the same skill area.");
        }
    }
}
