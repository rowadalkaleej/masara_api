using BuildingBlocks.Definitions;
using BuildingBlocks.Messaging;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.Checklists;

/// <summary>The empty file to fill in, an .xlsx with one row per item, in the format a load reads.</summary>
public sealed record GetChecklistTemplateQuery : IQuery<byte[]>;

/// <summary>What confirming the same file would do, row by row, with every error. Nothing is saved.</summary>
/// <param name="Id">The checklist that gets a new version; null for a new checklist.</param>
/// <param name="Input">The checklist's own fields, as the hand form sends them.</param>
public sealed record PreviewChecklistLoadQuery(Guid? Id, DefinitionInput Input, byte[] File) : IQuery<ChecklistLoadPreview>;

/// <summary>
/// Creates everything in the file in one step: the checklist or its new version, a skill item and an objective for each row,
/// and a goal for each goal text. All of it is usable at once and waits for a review. The file is checked again, and one
/// with an error is refused and leaves nothing behind.
/// </summary>
public sealed record LoadChecklistCommand(Guid? Id, DefinitionInput Input, byte[] File, uint? ExpectedVersion) : ICommand<ChecklistDetails>
{
    /// <summary>Far above a file with the most items a checklist has.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;
}

/// <param name="Errors">What stops the file from being confirmed. Two rows that give one Arabic goal of a skill area different
/// English texts are one: the later row has the code <c>catalog.checklist_file.goal_english_differs</c>.</param>
/// <param name="Notices">What the maintainer should know and may leave as it is.</param>
public sealed record ChecklistLoadPreview(
    IReadOnlyList<ChecklistFileRow> Rows, IReadOnlyList<ChecklistFileProblem> Errors, IReadOnlyList<ChecklistFileProblem> Notices)
{
    public bool CanConfirm => Errors.Count == 0;
}

/// <param name="Row">The row of the sheet; null when it is about the file.</param>
/// <param name="Column">One of <see cref="ChecklistFileColumns"/>; null when it is about the row or the file.</param>
public sealed record ChecklistFileProblem(int? Row, string? Column, string Code, string Detail);

/// <summary>One row as it was read. A goal without English has the English of the same goal in the file or in the catalog. Any
/// other text without English, and a goal nobody gave one, has the Arabic in both.</summary>
/// <param name="AgeRangeText">As written, like the texts of the skill area and the strategy: shown when nothing matches.</param>
public sealed record ChecklistFileRow(
    int Row,
    LocalizedText? Section,
    string? AgeRangeText,
    int? AgeFromMonths,
    int? AgeToMonths,
    LocalizedText? Item,
    string? SkillAreaText,
    EntryName? SkillArea,
    LocalizedText? Goal,
    string? StrategyText,
    EntryName? Strategy,
    LocalizedText? HomeActivity);

/// <summary>The columns of the file, in order.</summary>
public static class ChecklistFileColumns
{
    public const string SectionAr = "sectionAr";
    public const string SectionEn = "sectionEn";
    public const string AgeRange = "ageRange";
    public const string ItemAr = "itemAr";
    public const string ItemEn = "itemEn";
    public const string SkillArea = "skillArea";
    public const string GoalAr = "goalAr";
    public const string GoalEn = "goalEn";
    public const string Strategy = "strategy";
    public const string HomeActivityAr = "homeActivityAr";
    public const string HomeActivityEn = "homeActivityEn";

    public static IReadOnlyList<string> All { get; } =
        [SectionAr, SectionEn, AgeRange, ItemAr, ItemEn, SkillArea, GoalAr, GoalEn, Strategy, HomeActivityAr, HomeActivityEn];
}
