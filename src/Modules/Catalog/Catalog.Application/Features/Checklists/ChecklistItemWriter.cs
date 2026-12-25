using System.Globalization;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Application.Features.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Checklists;

/// <summary>
/// Saves the items of a checklist into the catalog, through the engine, so that each is checked, audited and reviewed like
/// one made in its own form. Only what differs from the items before is written: an entry someone edited on its own page is
/// not set back by a save of the checklist. Every item is checked, and each error names its item. The skill items go first,
/// all of them, because the objectives are checked against the saved ones.
/// </summary>
internal sealed class ChecklistItemWriter(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, DefinitionOrigin origin = DefinitionOrigin.ByHand)
{
    public const int MaxItems = 500;
    public const int MaxSectionLength = 200;

    private readonly DefinitionBatch batch = new(origin);
    private readonly Dictionary<(Guid SkillArea, LocalizedText Text, Guid? Subject), Guid> goals = [];
    private readonly Dictionary<Guid, Guid?> domains = [];

    /// <summary>One item on its way into the catalog.</summary>
    /// <param name="Current">What it was before; null for a new one.</param>
    private sealed record Write(ChecklistItemInput Item, LocalizedText? Section, ChecklistItem? Current, ItemErrors Errors)
    {
        public bool IsNewOrDiffers(bool moved) => Current is null || moved || SkillPart.Of(Item) != SkillPart.Of(Current);

        public Guid? SkillItem { get; set; }

        public Guid? Objective { get; set; }
    }

    /// <summary>Whether a skill item or an objective was written.</summary>
    public bool HasWritten { get; private set; }

    /// <param name="before">The items of the version that is edited; none for a new checklist.</param>
    public async Task<Result<IReadOnlyList<ChecklistItemRef>>> SaveAsync(
        ChecklistChange list, IReadOnlyList<ChecklistItemInput?> items, IReadOnlyList<ChecklistItem> before, CancellationToken ct)
    {
        if (items.Count > MaxItems)
        {
            return new ValidationError([new("items", "validation.invalid", $"A list of at most {MaxItems}.")]);
        }

        ItemErrors[] errors = [.. items.Select((_, i) => new ItemErrors(string.Create(CultureInfo.InvariantCulture, $"items[{i}]")))];
        List<Write> writes = await ReadAsync(list.Discipline, items, before, errors, ct);
        await SaveSkillItemsAsync(list, writes, ct);
        await SaveObjectivesAsync(list, writes, ct);

        FieldError[] found = [.. errors.SelectMany(e => e.All)];
        return found.Length > 0
            ? new ValidationError(found)
            : Result.Success<IReadOnlyList<ChecklistItemRef>>([.. writes.Select(w => new ChecklistItemRef(w.Section!, w.SkillItem!.Value, w.Objective))]);
    }

    /// <summary>Checks what the entries themselves do not, and finds what each item was. One that is nothing to save is left
    /// out, with its error.</summary>
    private async Task<List<Write>> ReadAsync(
        Guid discipline, IReadOnlyList<ChecklistItemInput?> items, IReadOnlyList<ChecklistItem> before, ItemErrors[] errors, CancellationToken ct)
    {
        var known = before.ToDictionary(b => b.Id);
        PickedItems picked = await PickedItems.ReadAsync(db, items.Select(i => i?.Id).OfType<Guid>().Where(id => !known.ContainsKey(id)), discipline, ct);
        HashSet<Guid> seen = [];
        List<Write> writes = [];
        foreach ((int i, ChecklistItemInput? item) in items.Index())
        {
            if (item is null)
            {
                errors[i].Add(string.Empty, "validation.invalid", "The value is not valid.");
                continue;
            }

            LocalizedText? section = Texts.Clean(item.Section);
            if (section is not { Ar.Length: <= MaxSectionLength, En.Length: <= MaxSectionLength })
            {
                errors[i].Add(".section", "validation.invalid", $"Write it in Arabic and in English, at most {MaxSectionLength} characters each.");
            }

            if (Texts.Clean(item.Goal) is null)
            {
                CheckHasNothingForAGoal(item, errors[i]);
            }

            ChecklistItem? current = null;
            if (item.Id is { } id)
            {
                if (!seen.Add(id))
                {
                    errors[i].Add(".id", "validation.invalid", "Each skill item is on the checklist once.");
                    continue;
                }

                current = known.GetValueOrDefault(id) ?? picked.Find(id, errors[i]);
                if (current is null)
                {
                    continue;
                }
            }

            writes.Add(new Write(item, section, current, errors[i]));
        }

        return writes;
    }

    private static void CheckHasNothingForAGoal(ChecklistItemInput item, ItemErrors errors)
    {
        const string code = "validation.not_allowed";
        const string detail = "It is kept with the goal. Give the item a goal first.";
        if (item.Subject is not null)
        {
            errors.Add(".subject", code, detail);
        }

        if (item.Strategy is not null)
        {
            errors.Add(".strategy", code, detail);
        }

        if (Texts.Clean(item.HomeActivity) is not null)
        {
            errors.Add(".homeActivity", code, detail);
        }
    }

    private async Task SaveSkillItemsAsync(ChecklistChange list, List<Write> writes, CancellationToken ct)
    {
        Guid[] changed = [.. writes.Where(w => w.IsNewOrDiffers(list.Moved)).Select(w => w.Current?.Id).OfType<Guid>()];
        Dictionary<Guid, ReferenceDefinition> stored = changed.Length == 0 ? []
            : await db.Definitions.Where(d => changed.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        foreach (Write w in writes)
        {
            w.SkillItem = w.IsNewOrDiffers(list.Moved)
                ? await SaveSkillItemAsync(list.Discipline, w, w.Current is { } current ? stored[current.Id] : null, ct)
                : w.Current!.Id;
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<Guid?> SaveSkillItemAsync(Guid discipline, Write w, ReferenceDefinition? existing, CancellationToken ct)
    {
        HasWritten = true;
        ChecklistItemInput item = w.Item;
        DefinitionInput input = new()
        {
            Code = existing?.Code ?? GeneratedCode.New(GeneratedCode.Checklist),
            ParentId = item.SkillArea,
            NameAr = item.Name?.Ar,
            NameEn = item.Name?.En,
            DescriptionAr = existing?.DescriptionAr,
            DescriptionEn = existing?.DescriptionEn,
            Attributes = Texts.AsSent(new JsonObject
            {
                [A.Type] = item.Type,
                [A.Discipline] = discipline.ToString(),
                [A.Unit] = Texts.Json(item.Unit),
                [A.Target] = item.Target,
                [A.Direction] = item.Direction,
                [A.AgeFromMonths] = item.AgeFromMonths,
                [A.AgeToMonths] = item.AgeToMonths,
            }),
        };
        return w.Errors.Accept(await WriteAsync(CatalogDefinitions.SkillItem, existing?.Id, input, ct), ItemFields.OfSkillItem, ".name");
    }

    private async Task SaveObjectivesAsync(ChecklistChange list, List<Write> writes, CancellationToken ct)
    {
        // Read at once, those that a goal given again takes back too: they are found by their code.
        Guid[] ids = [.. writes.Select(w => w.Current?.ObjectiveId).OfType<Guid>()];
        string[] codes = [.. writes.Where(w => w.Current is { ObjectiveId: null }).Select(w => ObjectiveCode(list.ChecklistId, w.Current!.Id))];
        bool any = writes.Exists(w => w.Current is not null && (Texts.Clean(w.Item.Goal) is null ? w.Current.ObjectiveId is not null : ChangeOf(list, w).Any));
        IQueryable<ReferenceDefinition> objectives = db.Definitions
            .Where(d => d.Type == CatalogDefinitions.Objective && (ids.Contains(d.Id) || codes.Contains(d.Code)));
        if (any && codes.Length > 0)
        {
            // One that is taken back is on no checklist, so nothing else keeps it.
            await db.KeepDefinitionsAsync(await objectives.Select(d => d.Id).ToListAsync(ct), ct);
        }

        List<ReferenceDefinition> stored = any ? await objectives.ToListAsync(ct) : [];
        var byId = stored.ToDictionary(o => o.Id);
        var byCode = stored.ToDictionary(o => o.Code, StringComparer.Ordinal);
        foreach (Write w in writes.Where(w => w.SkillItem is not null))
        {
            ReferenceDefinition? existing = w.Current?.ObjectiveId is { } id ? byId.GetValueOrDefault(id) : byCode.GetValueOrDefault(ObjectiveCode(list.ChecklistId, w.SkillItem!.Value));
            w.Objective = await SaveObjectiveAsync(list, w, existing, ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>What of the objective follows its item.</summary>
    /// <param name="Given">The item had no goal before.</param>
    private readonly record struct ObjectiveChange(bool Given, bool Renamed, bool Regrouped, bool Remeasured, bool Resuggested)
    {
        public bool Any => Given || Renamed || Regrouped || Remeasured || Resuggested;
    }

    private static ObjectiveChange ChangeOf(ChecklistChange list, Write w)
    {
        if (w.Current is not { ObjectiveId: not null } current)
        {
            return new ObjectiveChange(true, true, true, true, true);
        }

        ChecklistItemInput item = w.Item;
        return new ObjectiveChange(
            false,
            Renamed: Texts.Clean(item.Name) != current.Name,
            Regrouped: Texts.Clean(item.Goal) != current.Goal || item.Subject != current.Subject || item.SkillArea != current.SkillArea.Id,
            Remeasured: list.HasNewRule || ItemQuantity.Of(SkillPart.Of(item)) != ItemQuantity.Of(SkillPart.Of(current)),
            Resuggested: item.Strategy != current.Strategy?.Id || Texts.Clean(item.HomeActivity) != current.HomeActivity);
    }

    /// <summary>The objective of the item: one for this checklist and this skill item, however often its goal is taken away
    /// and given again. Null when the item has no goal, and one it had is then no longer offered.</summary>
    private async Task<Guid?> SaveObjectiveAsync(ChecklistChange list, Write w, ReferenceDefinition? existing, CancellationToken ct)
    {
        ChecklistItemInput item = w.Item;
        if (Texts.Clean(item.Goal) is not { } goalText)
        {
            if (w.Current?.ObjectiveId is { } former)
            {
                w.Errors.Accept(await engine.SetStatusAsync(CatalogDefinitions.Objective, former, false, batch, ct), ItemFields.OfObjective, ".goal");
            }

            return null;
        }

        ObjectiveChange change = ChangeOf(list, w);
        if (!change.Any)
        {
            return w.Current!.ObjectiveId;
        }

        HasWritten = true;
        Guid? goal = change.Regrouped || existing is null ? await GoalAsync(item.SkillArea!.Value, goalText, item.Subject, w.Errors, ct) : existing.ParentId;
        if (goal is null)
        {
            return null;
        }

        JsonObject attributes = existing is null ? ChecklistObjective.New() : DefinitionAttributes.Parse(existing.Attributes);
        if (change.Remeasured)
        {
            ChecklistObjective.Measure(attributes, ItemQuantity.Of(SkillPart.Of(item)), list.Rule);
        }

        if (change.Resuggested)
        {
            attributes[A.SuggestedStrategy] = item.Strategy?.ToString();
            attributes[A.SuggestedFamilyActivity] = Texts.Json(Texts.Clean(item.HomeActivity));
        }

        DefinitionInput input = new()
        {
            Code = existing?.Code ?? ObjectiveCode(list.ChecklistId, w.SkillItem!.Value),
            ParentId = goal,
            NameAr = change.Renamed || existing is null ? item.Name?.Ar : existing.NameAr,
            NameEn = change.Renamed || existing is null ? item.Name?.En : existing.NameEn,
            DescriptionAr = existing?.DescriptionAr,
            DescriptionEn = existing?.DescriptionEn,
            Attributes = Texts.AsSent(attributes),
            Links = existing is null ? new Dictionary<string, IReadOnlyList<Guid>> { [CatalogDefinitions.SkillItemLinks] = [w.SkillItem!.Value] } : null,
        };
        Guid? saved = w.Errors.Accept(await WriteAsync(CatalogDefinitions.Objective, existing?.Id, input, ct), ItemFields.OfObjective, ".goal");
        return saved is { } id && change.Given && existing is not null
            ? w.Errors.Accept(await engine.SetStatusAsync(CatalogDefinitions.Objective, id, true, batch, ct), ItemFields.OfObjective, ".goal")
            : saved;
    }

    /// <summary>The goal of the skill area with this text, made when there is none in use.</summary>
    private async Task<Guid?> GoalAsync(Guid skillArea, LocalizedText text, Guid? subject, ItemErrors errors, CancellationToken ct)
    {
        if (goals.TryGetValue((skillArea, text, subject), out Guid known))
        {
            return known;
        }

        string ofArea = new JsonObject { [A.SkillArea] = skillArea.ToString() }.ToJsonString();
        var same = await db.Definitions
            .Where(d => d.Type == CatalogDefinitions.Goal && d.Status == DefinitionStatus.Active && d.NameAr == text.Ar && d.NameEn == text.En
                && EF.Functions.JsonContains(d.Attributes, ofArea))
            .OrderBy(d => d.Code).Select(d => new { d.Id, d.Attributes }).ToListAsync(ct);
        if (same.Find(g => DefinitionAttributes.Parse(g.Attributes)[A.Subject]?.GetValue<string>() == subject?.ToString()) is { } found)
        {
            return goals[(skillArea, text, subject)] = found.Id;
        }

        if (!domains.TryGetValue(skillArea, out Guid? domain))
        {
            domains[skillArea] = domain = await db.Definitions.Where(d => d.Id == skillArea).Select(d => d.ParentId).FirstOrDefaultAsync(ct);
        }

        DefinitionInput input = new()
        {
            Code = GeneratedCode.New(GeneratedCode.Checklist),
            ParentId = domain,
            NameAr = text.Ar,
            NameEn = text.En,
            Attributes = Texts.AsSent(new JsonObject { [A.Subject] = subject?.ToString(), [A.SkillArea] = skillArea.ToString() }),
        };
        Guid? made = errors.Accept(await WriteAsync(CatalogDefinitions.Goal, null, input, ct), ItemFields.OfGoal, ".goal");
        if (made is { } id)
        {
            // Saved before the objectives under it are checked.
            goals[(skillArea, text, subject)] = id;
            await db.SaveChangesAsync(ct);
        }

        return made;
    }

    /// <param name="id">Null for a new entry.</param>
    private Task<Result<Guid>> WriteAsync(string type, Guid? id, DefinitionInput input, CancellationToken ct) =>
        id is { } existing ? engine.UpdateAsync(type, existing, input, batch, ct) : engine.CreateAsync(type, input, batch, ct);

    private static string ObjectiveCode(Guid checklist, Guid skillItem) => GeneratedCode.For(GeneratedCode.Checklist, checklist, skillItem);
}

/// <summary>Skill items the catalog has already, not yet on the checklist. Nothing else can be put on one: a tool is a test
/// with a score, not a skill.</summary>
internal sealed class PickedItems
{
    private readonly Dictionary<Guid, ChecklistItem> items = [];
    private readonly Dictionary<Guid, (string Code, string Detail)> refused = [];

    public static async Task<PickedItems> ReadAsync(CatalogDbContext db, IEnumerable<Guid> wanted, Guid discipline, CancellationToken ct)
    {
        PickedItems picked = new();
        Guid[] ids = [.. wanted.Distinct()];
        if (ids.Length == 0)
        {
            return picked;
        }

        await db.KeepDefinitionsAsync(ids, ct);
        List<ReferenceDefinition> rows = await db.Definitions.AsNoTracking().Where(d => ids.Contains(d.Id) && d.Type == CatalogDefinitions.SkillItem).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveStatus.ComputeAsync(db.Definitions, rows, ct);
        foreach (ReferenceDefinition row in rows)
        {
            if (DefinitionAttributes.Parse(row.Attributes)[A.Discipline]!.GetValue<string>() != discipline.ToString())
            {
                picked.refused[row.Id] = ("catalog.checklists.other_discipline", "The skill item is of another discipline.");
            }
            else if (!effective[row.Id])
            {
                picked.refused[row.Id] = ("validation.reference_inactive", "The skill item is inactive.");
            }
        }

        ChecklistItemRef[] refs = [.. rows.Where(r => !picked.refused.ContainsKey(r.Id)).Select(r => new ChecklistItemRef(new LocalizedText(null, null), r.Id, null))];
        foreach (ChecklistItem item in (await ChecklistReads.ReadItemsAsync(db, refs, ct)).Items)
        {
            picked.items[item.Id] = item;
        }

        return picked;
    }

    /// <summary>Null when it cannot be picked, with the reason among the errors.</summary>
    public ChecklistItem? Find(Guid id, ItemErrors errors)
    {
        if (items.TryGetValue(id, out ChecklistItem? item))
        {
            return item;
        }

        (string code, string detail) = refused.TryGetValue(id, out (string, string) why) ? why : ("validation.reference_not_found", "The id is not one of a skill item.");
        errors.Add(".id", code, detail);
        return null;
    }
}
