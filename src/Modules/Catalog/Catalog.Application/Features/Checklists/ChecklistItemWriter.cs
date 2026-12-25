using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Checklists;
using Catalog.Contracts.Objectives;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.Checklists;

/// <summary>
/// Saves the items of a checklist into the catalog, through the engine, so that each is checked, audited and reviewed like
/// one made in its own form. Only what differs from the items before is written: an entry someone edited on its own page is
/// not set back by a save of the checklist. Every item is checked, and each error names its item.
/// </summary>
internal sealed class ChecklistItemWriter(
    CatalogDbContext db, DefinitionEngine<CatalogDefinitions, CatalogDbContext> engine, DefinitionOrigin origin = DefinitionOrigin.ByHand)
{
    public const int MaxItems = 500;
    public const int MaxSectionLength = 200;

    /// <summary>Of every objective made from an item, until a maintainer writes another on its own page.</summary>
    private static readonly LocalizedText Condition = new("أثناء أنشطة اليوم الدراسي", "During the activities of the school day");

    /// <summary>A file makes many new entries at once.</summary>
    private readonly DefinitionBatch? batch = origin == DefinitionOrigin.Loaded ? new() : null;

    private readonly Dictionary<(Guid SkillArea, LocalizedText Text, Guid? Subject), Guid> goals = [];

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

        List<FieldError> errors = [];
        List<ChecklistItemRef> saved = [];
        HashSet<Guid> seen = [];
        for (int i = 0; i < items.Count; i++)
        {
            ItemErrors found = new(string.Create(CultureInfo.InvariantCulture, $"items[{i}]"));
            if (items[i] is not { } item)
            {
                found.Add(string.Empty, "validation.invalid", "The value is not valid.");
            }
            else if (await SaveItemAsync(list, item, before, seen, found, ct) is { } reference)
            {
                saved.Add(reference);
            }

            errors.AddRange(found.All);
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        await SaveBatchAsync(ct);
        return saved;
    }

    private async Task SaveBatchAsync(CancellationToken ct)
    {
        if (batch is not null)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<ChecklistItemRef?> SaveItemAsync(
        ChecklistChange list, ChecklistItemInput item, IReadOnlyList<ChecklistItem> before, HashSet<Guid> seen, ItemErrors errors, CancellationToken ct)
    {
        LocalizedText? section = Texts.Clean(item.Section);
        if (section is not { Ar.Length: <= MaxSectionLength, En.Length: <= MaxSectionLength })
        {
            errors.Add(".section", "validation.invalid", $"Write it in Arabic and in English, at most {MaxSectionLength} characters each.");
        }

        if (Texts.Clean(item.Goal) is null)
        {
            CheckHasNothingForAGoal(item, errors);
        }

        ChecklistItem? current = null;
        if (item.Id is { } id)
        {
            current = seen.Add(id) ? before.FirstOrDefault(b => b.Id == id) ?? await PickAsync(id, list.Discipline, errors, ct) : null;
            if (current is null)
            {
                errors.AddOnce(".id", "validation.invalid", "Each skill item is on the checklist once.");
                return null;
            }
        }

        Guid? skillItem = current is null || list.Moved || SkillPart.Of(item) != SkillPart.Of(current)
            ? await SaveSkillItemAsync(list.Discipline, item, current?.Id, errors, ct)
            : current.Id;
        if (skillItem is not { } saved)
        {
            return null;
        }

        Guid? objective = await SaveObjectiveAsync(list, item, current, saved, errors, ct);
        return errors.All.Count == 0 ? new ChecklistItemRef(section!, saved, objective) : null;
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

    /// <summary>A skill item the catalog has already, not yet on this checklist. Nothing else can be put on one: a tool is a
    /// test with a score, not a skill.</summary>
    private async Task<ChecklistItem?> PickAsync(Guid id, Guid discipline, ItemErrors errors, CancellationToken ct)
    {
        ReferenceDefinition? picked = await db.Definitions.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Type == CatalogDefinitions.SkillItem, ct);
        if (picked is null)
        {
            errors.Add(".id", "validation.reference_not_found", "The id is not one of a skill item.");
            return null;
        }

        if (DefinitionAttributes.Parse(picked.Attributes)["discipline"]!.GetValue<string>() != discipline.ToString())
        {
            errors.Add(".id", "catalog.checklists.other_discipline", "The skill item is of another discipline.");
            return null;
        }

        if (!(await EffectiveStatus.ComputeAsync(db.Definitions, [picked], ct))[id])
        {
            errors.Add(".id", "validation.reference_inactive", "The skill item is inactive.");
            return null;
        }

        return (await ChecklistReads.ReadItemsAsync(db, [new ChecklistItemRef(new LocalizedText(null, null), id, null)], ct)).Items[0];
    }

    private async Task<Guid?> SaveSkillItemAsync(Guid discipline, ChecklistItemInput item, Guid? id, ItemErrors errors, CancellationToken ct)
    {
        HasWritten = true;
        ReferenceDefinition? existing = id is null ? null : await db.Definitions.AsNoTracking().FirstAsync(d => d.Id == id, ct);
        DefinitionInput input = new()
        {
            Code = existing?.Code ?? NewCode(),
            ParentId = item.SkillArea,
            NameAr = item.Name?.Ar,
            NameEn = item.Name?.En,
            DescriptionAr = existing?.DescriptionAr,
            DescriptionEn = existing?.DescriptionEn,
            Attributes = Texts.Attributes(new
            {
                item.Type, discipline, item.Unit, item.Target, item.Direction, item.AgeFromMonths, item.AgeToMonths,
            }),
        };
        return errors.Accept(await WriteAsync(CatalogDefinitions.SkillItem, existing?.Id, input, ct), SkillItemField, ".name");
    }

    /// <summary>The objective of the item: one for this checklist and this skill item, however often its goal is taken away
    /// and given again. Null when the item has no goal, and one it had is then no longer offered.</summary>
    private async Task<Guid?> SaveObjectiveAsync(
        ChecklistChange list, ChecklistItemInput item, ChecklistItem? current, Guid skillItem, ItemErrors errors, CancellationToken ct)
    {
        if (Texts.Clean(item.Goal) is not { } goalText)
        {
            if (current?.ObjectiveId is { } former)
            {
                await engine.SetStatusAsync(CatalogDefinitions.Objective, former, false, ct);
            }

            return null;
        }

        LocalizedText? activity = Texts.Clean(item.HomeActivity);
        bool given = current?.ObjectiveId is null;
        bool renamed = given || Texts.Clean(item.Name) != current!.Name;
        bool regrouped = given || goalText != current!.Goal || item.Subject != current.Subject || item.SkillArea != current.SkillArea.Id;
        bool resuggested = given || item.Strategy != current!.Strategy?.Id || activity != current.HomeActivity;
        if (!renamed && !regrouped && !resuggested && !list.HasNewRule)
        {
            return current!.ObjectiveId;
        }

        HasWritten = true;
        string code = ObjectiveCode(list.ChecklistId, skillItem);
        ReferenceDefinition? existing = current is null ? null : await db.Definitions.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Type == CatalogDefinitions.Objective && d.Code == code, ct);
        Guid? goal = regrouped ? await GoalAsync(item.SkillArea!.Value, goalText, item.Subject, errors, ct) : existing!.ParentId;
        if (goal is null)
        {
            return null;
        }

        JsonObject attributes = existing is null ? Texts.Attributes(new { Condition }) : DefinitionAttributes.Parse(existing.Attributes);
        if (given || list.HasNewRule)
        {
            ChecklistMasteryRule rule = list.Rule;
            Set(attributes, new
            {
                criterion = new LocalizedText($"بنسبة {rule.Percent}٪ على الأقل", $"At least {rule.Percent}% correct"),
                measurementType = CatalogDefinitions.PercentCorrectType,
                target = rule.Percent,
                masteryRule = new MasteryRule(rule.Sessions, rule.Consecutive),
            });
        }

        if (resuggested)
        {
            Set(attributes, new { suggestedStrategy = item.Strategy, suggestedFamilyActivity = activity });
        }

        DefinitionInput input = new()
        {
            Code = code,
            ParentId = goal,
            NameAr = renamed ? item.Name?.Ar : existing!.NameAr,
            NameEn = renamed ? item.Name?.En : existing!.NameEn,
            DescriptionAr = existing?.DescriptionAr,
            DescriptionEn = existing?.DescriptionEn,
            Attributes = attributes,
            Links = existing is null ? new Dictionary<string, IReadOnlyList<Guid>> { [CatalogDefinitions.SkillItemLinks] = [skillItem] } : null,
        };
        Guid? saved = errors.Accept(await WriteAsync(CatalogDefinitions.Objective, existing?.Id, input, ct), ObjectiveField, ".goal");
        if (saved is { } id && given && existing is not null)
        {
            await engine.SetStatusAsync(CatalogDefinitions.Objective, id, true, ct);
        }

        return saved;
    }

    /// <summary>The goal of the skill area with this text, made when there is none in use.</summary>
    private async Task<Guid?> GoalAsync(Guid skillArea, LocalizedText text, Guid? subject, ItemErrors errors, CancellationToken ct)
    {
        if (goals.TryGetValue((skillArea, text, subject), out Guid known))
        {
            return known;
        }

        string ofArea = Texts.Attributes(new { skillArea }).ToJsonString();
        List<ReferenceDefinition> same = await db.Definitions.AsNoTracking()
            .Where(d => d.Type == CatalogDefinitions.Goal && d.Status == DefinitionStatus.Active && d.NameAr == text.Ar && d.NameEn == text.En
                && EF.Functions.JsonContains(d.Attributes, ofArea))
            .OrderBy(d => d.Code).ToListAsync(ct);
        if (same.Find(g => DefinitionAttributes.Parse(g.Attributes)["subject"]?.GetValue<string>() == subject?.ToString()) is { } found)
        {
            return goals[(skillArea, text, subject)] = found.Id;
        }

        DefinitionInput input = new()
        {
            Code = NewCode(),
            ParentId = await db.Definitions.Where(d => d.Id == skillArea).Select(d => d.ParentId).FirstAsync(ct),
            NameAr = text.Ar,
            NameEn = text.En,
            Attributes = Texts.Attributes(new { subject, skillArea }),
        };
        Guid? made = errors.Accept(await WriteAsync(CatalogDefinitions.Goal, null, input, ct), GoalField, ".goal");
        if (made is { } id)
        {
            // Saved before the objectives under it are checked.
            goals[(skillArea, text, subject)] = id;
            await SaveBatchAsync(ct);
        }

        return made;
    }

    /// <param name="id">Null for a new entry.</param>
    private async Task<Result<Guid>> WriteAsync(string type, Guid? id, DefinitionInput input, CancellationToken ct)
    {
        if (id is null && batch is not null)
        {
            return await engine.CreateAsync(type, input, batch, ct);
        }

        await SaveBatchAsync(ct);
        batch?.Clear();
        Result<DefinitionDetails> saved = id is { } existing
            ? await engine.UpdateAsync(type, existing, input, null, origin, ct)
            : await engine.CreateAsync(type, input, ct);
        return saved.IsSuccess ? saved.Value!.Id : saved.Error;
    }

    private static void Set<T>(JsonObject attributes, T values)
    {
        foreach ((string name, JsonNode? value) in Texts.Attributes(values))
        {
            attributes[name] = value?.DeepClone();
        }
    }

    private static string ObjectiveCode(Guid checklist, Guid skillItem) =>
        $"CL-{Convert.ToHexString(SHA256.HashData([.. checklist.ToByteArray(), .. skillItem.ToByteArray()]))}"[..ReferenceDefinition.CodeMaxLength];

    private static string NewCode() => $"CL-{Guid.CreateVersion7():N}"[..ReferenceDefinition.CodeMaxLength];

    /// <summary>The fields of the skill item form, as the item names them.</summary>
    private static string SkillItemField(string field) => field switch
    {
        "parentId" => ".skillArea",
        "nameAr" => ".name.ar",
        "nameEn" => ".name.en",
        "attributes.discipline" => ".id",
        _ => field.Replace("attributes", string.Empty, StringComparison.Ordinal),
    };

    private static string GoalField(string field) => field switch
    {
        "nameAr" => ".goal.ar",
        "nameEn" => ".goal.en",
        "attributes.subject" => ".subject",
        _ => ".skillArea",
    };

    private static string ObjectiveField(string field) => field switch
    {
        "attributes.suggestedStrategy" => ".strategy",
        "attributes.suggestedFamilyActivity" => ".homeActivity",
        _ => ".goal",
    };

    /// <summary>What the skill item holds, to tell whether it changed.</summary>
    private sealed record SkillPart(
        LocalizedText? Name, string? Type, LocalizedText? Unit, decimal? Target, string? Direction, int? From, int? To, Guid? SkillArea)
    {
        public static SkillPart Of(ChecklistItemInput i) => new(
            Texts.Clean(i.Name), Canonical(i.Type, CatalogDefinitions.SkillItemTypes), Texts.Clean(i.Unit), i.Target,
            Canonical(i.Direction, CatalogDefinitions.Directions), i.AgeFromMonths, i.AgeToMonths, i.SkillArea);

        public static SkillPart Of(ChecklistItem i) =>
            new(i.Name, i.Type, i.Unit, i.Target, i.Direction, i.AgeFromMonths, i.AgeToMonths, i.SkillArea.Id);

        private static string? Canonical(string? value, IReadOnlyList<string> values) =>
            string.IsNullOrWhiteSpace(value) ? null : values.FirstOrDefault(v => v.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? value;
    }
}

/// <summary>What the items of a checklist take from it.</summary>
/// <param name="Moved">It changed its discipline, and its items go with it.</param>
/// <param name="HasNewRule">It changed its mastery rule, and the objectives of its items follow.</param>
/// <param name="Reworded">It changed its name or its description.</param>
internal sealed record ChecklistChange(Guid ChecklistId, Guid Discipline, ChecklistMasteryRule Rule, bool Moved, bool HasNewRule, bool Reworded)
{
    /// <param name="before">Null for a new checklist.</param>
    public static ChecklistChange Of(DefinitionDetails now, DefinitionDetails? before)
    {
        (Guid discipline, ChecklistMasteryRule rule) = Read(now);
        (Guid Discipline, ChecklistMasteryRule Rule) old = before is null ? (discipline, rule) : Read(before);
        return new ChecklistChange(now.Id, discipline, rule, discipline != old.Discipline, rule != old.Rule, before is not null && Words(now) != Words(before));
    }

    private static (string, string, string?, string?) Words(DefinitionDetails d) => (d.NameAr, d.NameEn, d.DescriptionAr, d.DescriptionEn);

    private static (Guid Discipline, ChecklistMasteryRule Rule) Read(DefinitionDetails checklist) =>
        (checklist.Attributes.GetProperty("discipline").Deserialize<Guid>(),
            checklist.Attributes.GetProperty("masteryRule").Deserialize<ChecklistMasteryRule>(JsonSerializerOptions.Web)!);
}

/// <summary>The errors of one item, under its place in the list.</summary>
internal sealed class ItemErrors(string at)
{
    private readonly List<FieldError> all = [];

    public IReadOnlyList<FieldError> All => all;

    public void Add(string field, string code, string detail) => all.Add(new FieldError(at + field, code, detail));

    public void AddOnce(string field, string code, string detail)
    {
        if (all.All(e => e.Field != at + field))
        {
            Add(field, code, detail);
        }
    }

    /// <summary>The id of the entry the engine saved, or its errors under the item's own field names.</summary>
    public Guid? Accept(Result<Guid> saved, Func<string, string> fieldOf, string otherwise)
    {
        if (saved.IsSuccess)
        {
            return saved.Value;
        }

        if (saved.Error is ValidationError invalid)
        {
            foreach (FieldError e in invalid.Errors)
            {
                Add(fieldOf(e.Field), e.Code, e.Detail);
            }
        }
        else
        {
            Add(otherwise, saved.Error.Code, saved.Error.Description);
        }

        return null;
    }
}

internal static class Texts
{
    /// <summary>Trimmed as the engine stores it. Null when neither language has any text.</summary>
    public static LocalizedText? Clean(LocalizedText? text)
    {
        LocalizedText clean = new(Clean(text?.Ar), Clean(text?.En));
        return clean is { Ar: null, En: null } ? null : clean;
    }

    /// <summary>As if they came with a request: the engine reads parsed JSON.</summary>
    public static JsonObject Attributes<T>(T values) => JsonSerializer.SerializeToNode(values, JsonSerializerOptions.Web)!.AsObject();

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
