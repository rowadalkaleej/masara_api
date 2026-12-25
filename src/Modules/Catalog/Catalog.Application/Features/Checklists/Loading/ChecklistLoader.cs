using System.Globalization;
using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Domain.Checklists;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Columns = Catalog.Contracts.Checklists.ChecklistFileColumns;

namespace Catalog.Application.Features.Checklists.Loading;

/// <param name="Checklist">What was saved; null when the file has an error, and the transaction is then to be rolled back.</param>
internal sealed record ChecklistLoad(ChecklistLoadPreview Preview, DefinitionDetails? Checklist);

/// <summary>
/// Loads a checklist file through the same code as the hand form, inside the transaction of the caller. A preview is the same
/// load, rolled back: it finds what the confirmation would find, and nothing else decides whether a file is right.
/// </summary>
internal sealed class ChecklistLoader(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, ICurrentUser user, TimeProvider clock)
{
    /// <param name="Number">Of the version the load makes.</param>
    /// <param name="Known">The items the checklist has or had, as the catalog has them today.</param>
    private sealed record Target(DefinitionDetails Entry, ChecklistChange Change, int Number, IReadOnlyList<ChecklistItem> Known);

    public async Task<Result<ChecklistLoad>> LoadAsync(Guid? id, DefinitionInput input, byte[] file, uint? expectedVersion, CancellationToken ct)
    {
        ChecklistSheet sheet = ChecklistTemplate.Read(file);
        ChecklistFileProblems problems = new(sheet.Problems);
        if (sheet.Lines.Count == 0)
        {
            return new ChecklistLoad(problems.Preview([]), null);
        }

        Result<Target> opened = id is { } existing ? await OpenAsync(existing, input, expectedVersion, ct) : await CreateAsync(input, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        Target target = opened.Value!;
        ChecklistFileCheck check = await ChecklistFileCheck.CreateAsync(db, ct);
        ChecklistFileRow[] rows = await ChecklistFileGoals.CompleteAsync(db, [.. sheet.Lines.Select(l => check.Read(l, problems))], problems, ct);
        ChecklistItemInput[] items = await ItemsAsync(rows, target.Known, problems, ct);
        Result<IReadOnlyList<ChecklistItemRef>> saved = await new ChecklistItemWriter(db, engine, DefinitionOrigin.Loaded)
            .SaveAsync(target.Change, items, target.Known, ct);
        if (saved.Error is ValidationError invalid)
        {
            foreach (FieldError e in invalid.Errors)
            {
                (int index, string column) = Place(e.Field);
                problems.ErrorOnce(rows[index].Row, column, e.Code, e.Detail);
            }
        }

        if (problems.HasErrors || saved.IsFailure)
        {
            return new ChecklistLoad(problems.Preview(rows), null);
        }

        db.ChecklistVersions.Add(ChecklistVersion.Create(
            target.Entry.Id, target.Number, ChecklistReads.Serialize(saved.Value!), clock.GetUtcNow(), user.UserId));
        await db.SaveChangesAsync(ct);
        return new ChecklistLoad(problems.Preview(rows), target.Entry);
    }

    private async Task<Result<Target>> CreateAsync(DefinitionInput input, CancellationToken ct)
    {
        Result<DefinitionDetails> entry = await engine.CreateAsync(CatalogDefinitions.Checklist, input, DefinitionOrigin.Loaded, ct);
        return entry.IsSuccess ? new Target(entry.Value!, ChecklistChange.Of(entry.Value!, null), 1, []) : entry.Error;
    }

    /// <summary>The current version keeps what it holds before anything of it changes, whether or not a diagnosis used it.</summary>
    private async Task<Result<Target>> OpenAsync(Guid id, DefinitionInput input, uint? expectedVersion, CancellationToken ct)
    {
        await ChecklistPages.LockAsync(db, id, ct);
        Result<DefinitionDetails> before = await engine.GetAsync(CatalogDefinitions.Checklist, id, ct);
        if (before.IsFailure)
        {
            return before.Error;
        }

        List<ChecklistVersion> versions = await db.ChecklistVersions.Where(v => v.ChecklistId == id).OrderByDescending(v => v.Number).ToListAsync(ct);
        ChecklistVersion current = versions[0];
        if (expectedVersion is { } expected && expected != (await ChecklistReads.ReadAsync(db, before.Value!.Version, current, ct)).Stamp)
        {
            return ConcurrencyErrors.Conflict;
        }

        if (current.Content is null)
        {
            current.Freeze(JsonSerializer.Serialize(await ChecklistReads.SnapshotAsync(db, current, ct), JsonSerializerOptions.Web));
        }

        IReadOnlyList<ChecklistItem> known = await KnownAsync(versions, ct);
        Result<DefinitionDetails> entry = await engine.UpdateAsync(CatalogDefinitions.Checklist, id, input, null, DefinitionOrigin.Loaded, ct);
        return entry.IsSuccess ? new Target(entry.Value!, ChecklistChange.Of(entry.Value!, before.Value), current.Number + 1, known) : entry.Error;
    }

    /// <summary>The items of the versions, the newest first. One that only an earlier version has may be deleted since.</summary>
    private async Task<IReadOnlyList<ChecklistItem>> KnownAsync(List<ChecklistVersion> versions, CancellationToken ct)
    {
        ChecklistItemRef[] all = [.. versions.SelectMany(ChecklistReads.ItemsOf).DistinctBy(i => i.SkillItem)];
        Guid[] ids = [.. all.Select(i => i.SkillItem), .. all.Select(i => i.Objective).OfType<Guid>()];
        HashSet<Guid> kept = [.. await db.Definitions.Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToListAsync(ct)];
        ChecklistItemRef[] refs =
        [
            .. all.Where(i => kept.Contains(i.SkillItem)).Select(i => i with { Objective = i.Objective is { } o && kept.Contains(o) ? o : null }),
        ];
        return (await ChecklistReads.ReadItemsAsync(db, refs, ct)).Items;
    }

    /// <summary>The rows as the hand form would send them. The file does not say how an item is measured: a new one is
    /// answered yes or no, and one the checklist knows stays as it is.</summary>
    private async Task<ChecklistItemInput[]> ItemsAsync(
        ChecklistFileRow[] rows, IReadOnlyList<ChecklistItem> known, ChecklistFileProblems problems, CancellationToken ct)
    {
        ChecklistItem?[] same = Match(rows, known);
        Guid[] ids = [.. same.OfType<ChecklistItem>().Select(i => i.Id)];
        HashSet<Guid> inactive = [.. await db.Definitions.Where(d => ids.Contains(d.Id) && d.Status != DefinitionStatus.Active).Select(d => d.Id).ToListAsync(ct)];
        HashSet<Guid> academic =
        [
            .. await db.Definitions
                .Where(a => a.Type == CatalogDefinitions.SkillArea
                    && db.Definitions.Any(d => d.Id == a.ParentId && d.Type == CatalogDefinitions.Domain && d.Code == CatalogDefinitions.AcademicDomainCode))
                .Select(a => a.Id).ToListAsync(ct),
        ];

        return [.. rows.Select((r, i) => Item(r, same[i]))];

        ChecklistItemInput Item(ChecklistFileRow row, ChecklistItem? item)
        {
            if (item is not null && inactive.Contains(item.Id))
            {
                problems.ErrorOnce(row.Row, Columns.ItemAr, "validation.reference_inactive", "The checklist had this item, and it is inactive in the catalog.");
            }

            Guid? subject = item is not null && item.SkillArea.Id == row.SkillArea?.Id ? item.Subject : null;
            if (row.SkillArea is { } area && academic.Contains(area.Id) && subject is null)
            {
                problems.ErrorOnce(row.Row, Columns.SkillArea, "catalog.checklist_file.academic_goal",
                    "A goal in the Academic domain names a subject, which the file has no column for. Enter this item by hand.");
            }

            bool hasGoal = row.Goal is not null;
            return new ChecklistItemInput(
                item?.Id, row.Section, row.Item, item?.Type ?? CatalogDefinitions.YesNoType, item?.Unit, item?.Target, item?.Direction,
                row.AgeFromMonths, row.AgeToMonths, row.SkillArea?.Id, row.Goal, hasGoal ? subject : null,
                hasGoal ? row.Strategy?.Id : null, hasGoal ? row.HomeActivity : null);
        }
    }

    /// <summary>Which known item each row is. The surest likeness goes first for all rows, so that no row takes the item of
    /// another.</summary>
    private static ChecklistItem?[] Match(ChecklistFileRow[] rows, IReadOnlyList<ChecklistItem> known)
    {
        Func<ChecklistFileRow, ChecklistItem, bool>[] likenesses =
        [
            (r, i) => r.SkillArea?.Id == i.SkillArea.Id && Same(r.Item?.Ar, i.Name.Ar),
            (r, i) => r.SkillArea?.Id == i.SkillArea.Id && Same(r.Item?.En, i.Name.En),
            (r, i) => Same(r.Item?.Ar, i.Name.Ar),
        ];
        var same = new ChecklistItem?[rows.Length];
        List<ChecklistItem> left = [.. known];
        foreach (Func<ChecklistFileRow, ChecklistItem, bool> isLike in likenesses)
        {
            for (int r = 0; r < rows.Length; r++)
            {
                if (same[r] is null && left.Find(i => isLike(rows[r], i)) is { } found)
                {
                    same[r] = found;
                    left.Remove(found);
                }
            }
        }

        return same;

        static bool Same(string? one, string? other) => one is not null && other is not null && FileText.Key(one) == FileText.Key(other);
    }

    /// <summary>"items[4].name.en" is about row 4 of the list and its English item.</summary>
    private static (int Index, string Column) Place(string field)
    {
        int end = field.IndexOf(']', StringComparison.Ordinal);
        int index = int.Parse(field.AsSpan("items[".Length, end - "items[".Length), CultureInfo.InvariantCulture);
        return (index, field[(end + 1)..] switch
        {
            ".name.en" => Columns.ItemEn,
            ".section" => Columns.SectionAr,
            ".ageFromMonths" or ".ageToMonths" => Columns.AgeRange,
            ".skillArea" or ".subject" => Columns.SkillArea,
            ".goal" or ".goal.ar" => Columns.GoalAr,
            ".goal.en" => Columns.GoalEn,
            ".strategy" => Columns.Strategy,
            ".homeActivity" => Columns.HomeActivityAr,
            _ => Columns.ItemAr,
        });
    }
}
