using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Definitions;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Education.Contracts;
using Education.Domain.Structure;
using Education.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using E = Education.Contracts.EducationDefinitions;

namespace Education.Infrastructure.Structure;

/// <summary>
/// The common definition rules (requirements §1) for Education's stages, grades, subjects and programs, each in its own
/// table. It answers the same messages and returns the same shapes as the shared definition engine, so the HTTP
/// contract of <c>/api/v1/education/{stages|grades|subjects|programs}</c> is unchanged: typed columns are read into
/// and written from the <c>attributes</c> object, and a program's join tables into and from <c>links</c>.
/// </summary>
internal sealed partial class StructureService(
    EducationDbContext db,
    IDefinitionDirectory directory,
    IEnumerable<IDefinitionUsageProvider> usageProviders,
    ICurrentUser currentUser,
    TimeProvider clock)
{
    private static readonly Error UnknownType = Error.NotFound("common.not_found", "The requested resource was not found.");

    // ---------------------------------------------------------------- queries

    public async Task<Result<PageResponse<DefinitionListItem>>> ListAsync(string type, DefinitionListFilter filter, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        IQueryable<EducationDefinition> rows = Rows(type).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            string pattern = $"%{EscapeLike(filter.Search.Trim())}%";
            rows = rows.Where(d => EF.Functions.ILike(d.Code, pattern) || EF.Functions.ILike(d.NameAr, pattern) || EF.Functions.ILike(d.NameEn, pattern));
        }

        if (filter.Active is { } active)
        {
            StructureStatus status = active ? StructureStatus.Active : StructureStatus.Inactive;
            rows = rows.Where(d => d.Status == status);
        }

        if (filter.ParentId is { } parentId)
        {
            rows = UnderParent(type, rows, parentId);
        }
        else if (filter.RootsOnly && type == E.Grade)
        {
            rows = rows.Where(_ => false);
        }

        if (filter.AncestorId is { } ancestorId)
        {
            rows = UnderParent(type, rows, ancestorId);
        }

        rows = Sort(rows, filter.Sort, type, spec);
        (int page, int pageSize) = PageResponse<DefinitionListItem>.Normalize(filter.Page, filter.PageSize);
        int total = await rows.CountAsync(ct);
        if (!PageWindow.TrySkip(page, pageSize, out int skip))
        {
            return PageResponse<DefinitionListItem>.Empty(page, pageSize, total);
        }

        List<EducationDefinition> items = await rows.Skip(skip).Take(pageSize).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveAsync(items, ct);
        Guid[] pageIds = [.. items.Select(i => i.Id)];
        Dictionary<Guid, int> childCounts = type == E.Stage
            ? await db.Grades.AsNoTracking().Where(g => pageIds.Contains(g.StageId)).GroupBy(g => g.StageId)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct)
            : [];

        return new PageResponse<DefinitionListItem>(
            [.. items.Select(d => new DefinitionListItem(
                d.Id, d.Code, d.NameAr, d.NameEn, ParentOf(d), d.Sequence, d.IsActive, effective[d.Id], false, 1,
                childCounts.GetValueOrDefault(d.Id), JsonElement.Parse(AttributesOf(d).ToJsonString()), d.CreatedAt))],
            page, pageSize, total);
    }

    public async Task<Result<DefinitionDetails>> GetAsync(string type, Guid id, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        return await Rows(type).AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct) is { } definition
            ? await DetailsAsync(spec, definition, ct)
            : NotFound(spec);
    }

    public async Task<Result<IReadOnlyList<DefinitionSummary>>> LookupAsync(
        string type, string? search, Guid? parentId, Guid? ancestorId, bool includeInactive, IReadOnlyList<Guid>? ids, int limitWanted, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is null)
        {
            return UnknownType;
        }

        IQueryable<EducationDefinition> rows = Rows(type).AsNoTracking();
        int limit = Math.Clamp(limitWanted, 1, 500);
        if (ids is { Count: > 0 })
        {
            // Bounded like a search: a picker resolves at most one page of selected ids per call.
            Guid[] wanted = [.. ids.Distinct().Take(500)];
            rows = rows.Where(d => wanted.Contains(d.Id));
            limit = wanted.Length;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(search))
            {
                string pattern = $"%{EscapeLike(search.Trim())}%";
                rows = rows.Where(d => EF.Functions.ILike(d.Code, pattern) || EF.Functions.ILike(d.NameAr, pattern) || EF.Functions.ILike(d.NameEn, pattern));
            }

            if (parentId is { } p)
            {
                rows = UnderParent(type, rows, p);
            }

            if (ancestorId is { } a)
            {
                rows = UnderParent(type, rows, a);
            }

            if (!includeInactive)
            {
                rows = rows.Where(d => d.Status == StructureStatus.Active);
            }
        }

        rows = type == E.Grade
            ? rows.OrderBy(d => ((Grade)d).StageId).ThenBy(d => d.Sequence).ThenBy(d => d.Code)
            : rows.OrderBy(d => d.Sequence).ThenBy(d => d.Code);
        List<EducationDefinition> items = await rows.Take(limit * 2).ToListAsync(ct);
        IReadOnlyDictionary<Guid, bool> effective = await EffectiveAsync(items, ct);
        return Result.Success<IReadOnlyList<DefinitionSummary>>(
        [
            .. items.Select(d => Summary(d, effective[d.Id]))
                .Where(s => includeInactive || ids is { Count: > 0 } || s.IsEffectivelyActive)
                .Take(limit),
        ]);
    }

    public async Task<Result<IReadOnlyList<UsageCount>>> UsageAsync(string type, Guid id, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (!await Rows(type).AnyAsync(d => d.Id == id, ct))
        {
            return NotFound(spec);
        }

        return Result.Success(await CountUsageAsync(spec, id, ct));
    }

    // ---------------------------------------------------------------- commands

    public async Task<Result<DefinitionDetails>> CreateAsync(string type, DefinitionInput input, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        List<FieldError> errors = [];
        string code = EducationDefinition.NormalizeCode(input.Code ?? string.Empty);
        if (!CodePattern().IsMatch(code))
        {
            errors.Add(new FieldError("code", $"{spec.ErrorPrefix}.code_invalid", "2 to 30 characters: A–Z, 0–9, '-' or '_'."));
        }

        var id = Guid.CreateVersion7();
        Prepared? prepared = await PrepareAsync(spec, null, id, input, errors, ct);
        if (errors.Count > 0 || prepared is null)
        {
            return new ValidationError(errors);
        }

        if (await Rows(type).AnyAsync(d => d.Code == code, ct))
        {
            return Error.Conflict($"{spec.ErrorPrefix}.code_taken", "Another definition of this type already uses this code.");
        }

        if (await NameTakenAsync(spec, null, input.ParentId, prepared.NameAr, prepared.NameEn, ct) is { } nameError)
        {
            return nameError;
        }

        if (StageAgeError(type, prepared) is { } ruleError)
        {
            return ruleError;
        }

        int sequence = await NextSequenceAsync(type, input.ParentId, ct);
        DateTimeOffset now = clock.GetUtcNow();
        EducationDefinition definition = type switch
        {
            E.Stage => Stage.Create(id, code, sequence, now, currentUser.UserId),
            E.Grade => Grade.Create(id, input.ParentId!.Value, code, sequence, now, currentUser.UserId),
            E.Subject => Subject.Create(id, code, sequence, now, currentUser.UserId),
            _ => Program.Create(id, code, sequence, now, currentUser.UserId),
        };
        definition.SetNames(prepared.NameAr, prepared.NameEn, input.DescriptionAr, input.DescriptionEn);
        ApplyAttributes(definition, prepared.Attributes);
        db.Add(definition);
        if (definition is Program program)
        {
            await ApplyLinksAsync(program, prepared.Links, ct);
        }

        await db.SaveChangesAsync(ct);
        return await DetailsAsync(spec, definition, ct);
    }

    public async Task<Result<DefinitionDetails>> UpdateAsync(string type, Guid id, DefinitionInput input, uint? expectedVersion, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (await Rows(type).FirstOrDefaultAsync(d => d.Id == id, ct) is not { } definition)
        {
            return NotFound(spec);
        }

        if (expectedVersion is { } expected && expected != definition.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        List<FieldError> errors = [];
        if (input.Code is { } code && !string.IsNullOrWhiteSpace(code) && EducationDefinition.NormalizeCode(code) != definition.Code)
        {
            errors.Add(new FieldError("code", $"{spec.ErrorPrefix}.code_immutable", "The code cannot be changed."));
        }

        Prepared? prepared = await PrepareAsync(spec, definition, id, input, errors, ct);
        if (errors.Count > 0 || prepared is null)
        {
            return new ValidationError(errors);
        }

        if (await NameTakenAsync(spec, id, input.ParentId, prepared.NameAr, prepared.NameEn, ct) is { } nameError)
        {
            return nameError;
        }

        if (StageAgeError(type, prepared) is { } ruleError)
        {
            return ruleError;
        }

        // A grade moves to another stage only while nothing references it (FR-EDU-030).
        if (definition is Grade grade && input.ParentId is { } stageId && grade.StageId != stageId)
        {
            if ((await CountUsageAsync(spec, grade.Id, ct)).Count > 0)
            {
                return Error.Conflict("education.grades.in_use", "A grade in use cannot move to another stage.");
            }

            Guid oldStage = grade.StageId;
            grade.MoveTo(stageId, await NextSequenceAsync(type, stageId, ct));
            await RenumberAsync(type, oldStage, grade.Id, ct);
        }

        definition.SetNames(prepared.NameAr, prepared.NameEn, input.DescriptionAr, input.DescriptionEn);
        ApplyAttributes(definition, prepared.Attributes);
        if (definition is Program program)
        {
            await ApplyLinksAsync(program, prepared.Links, ct);
        }

        await db.SaveChangesAsync(ct);
        return await DetailsAsync(spec, definition, ct);
    }

    public async Task<Result<DefinitionDetails>> SetStatusAsync(string type, Guid id, bool active, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (await Rows(type).FirstOrDefaultAsync(d => d.Id == id, ct) is not { } definition)
        {
            return NotFound(spec);
        }

        StructureStatus status = active ? StructureStatus.Active : StructureStatus.Inactive;
        if (definition.Status != status)
        {
            definition.SetStatus(status);
            await db.SaveChangesAsync(ct);
        }

        return await DetailsAsync(spec, definition, ct);
    }

    public async Task<Result> DeleteAsync(string type, Guid id, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (await Rows(type).FirstOrDefaultAsync(d => d.Id == id, ct) is not { } definition)
        {
            return NotFound(spec);
        }

        IReadOnlyList<UsageCount> usage = await CountUsageAsync(spec, id, ct);
        if (usage.Sum(u => u.Count) > 0)
        {
            return Error.Conflict($"{spec.ErrorPrefix}.in_use", "This definition is in use. Deactivate it instead.")
                .WithExtension("usage", usage);
        }

        // A program's own link rows go with it (cascade).
        db.Remove(definition);
        await db.SaveChangesAsync(ct);
        await RenumberAsync(type, ParentOf(definition), null, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> ReorderAsync(string type, Guid? parentId, IReadOnlyList<Guid> orderedIds, CancellationToken ct)
    {
        if (E.Registry.ByKey(type) is not { } spec)
        {
            return UnknownType;
        }

        if (!spec.Ordered)
        {
            return Error.BadRequest($"{spec.ErrorPrefix}.not_ordered", "This definition type has no display order.");
        }

        List<EducationDefinition> siblings = await Siblings(type, parentId).ToListAsync(ct);
        if (orderedIds.Count != siblings.Count || orderedIds.Distinct().Count() != orderedIds.Count
            || !siblings.All(s => orderedIds.Contains(s.Id)))
        {
            return new ValidationError([new FieldError("ids", $"{spec.ErrorPrefix}.sequence_invalid", "The order must list every sibling exactly once.")]);
        }

        for (int i = 0; i < orderedIds.Count; i++)
        {
            EducationDefinition sibling = siblings.First(s => s.Id == orderedIds[i]);
            if (sibling.Sequence != i + 1)
            {
                sibling.SetSequence(i + 1);
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ---------------------------------------------------------------- shared reads (directory)

    public static string TypeOf(EducationDefinition d) => d switch
    {
        Stage => E.Stage,
        Grade => E.Grade,
        Subject => E.Subject,
        _ => E.Program,
    };

    public static Guid? ParentOf(EducationDefinition d) => d is Grade g ? g.StageId : null;

    public static DefinitionSummary Summary(EducationDefinition d, bool effectivelyActive) =>
        new(d.Id, TypeOf(d), d.Code, d.NameAr, d.NameEn, ParentOf(d), d.Sequence, d.IsActive, effectivelyActive && d.IsActive);

    /// <summary>The <c>attributes</c> object of the API, in spec order, empty values left out.</summary>
    public static JsonObject AttributesOf(EducationDefinition d)
    {
        JsonObject result = [];
        switch (d)
        {
            case Stage s:
                if (s.AgeMinMonths is { } min)
                {
                    result["ageMinMonths"] = min;
                }

                if (s.AgeMaxMonths is { } max)
                {
                    result["ageMaxMonths"] = max;
                }

                break;
            case Program p:
                if (Localized(p.ObjectivesAr, p.ObjectivesEn) is { } objectives)
                {
                    result["objectives"] = objectives;
                }

                if (Localized(p.EligibilityAr, p.EligibilityEn) is { } eligibility)
                {
                    result["eligibility"] = eligibility;
                }

                if (p.DurationValue is { } value && p.DurationUnit is { } unit)
                {
                    result["duration"] = new JsonObject { ["value"] = value, ["unit"] = unit.ToString() };
                }

                if (p.ResultLayout is { } programLayout)
                {
                    result["resultLayout"] = programLayout.ToString();
                }

                break;
            case Grade g when g.ResultLayout is { } gradeLayout:
                result["resultLayout"] = gradeLayout.ToString();
                break;
        }

        return result;
    }

    // ---------------------------------------------------------------- internals

    private sealed record Prepared(string NameAr, string NameEn, JsonObject Attributes, IReadOnlyDictionary<string, IReadOnlyList<Guid>> Links);

    [GeneratedRegex("^[A-Z0-9_-]{2,30}$")]
    private static partial Regex CodePattern();

    private static Error NotFound(DefinitionTypeSpec spec) => Error.NotFound($"{spec.ErrorPrefix}.not_found", "The definition was not found.");

    private IQueryable<EducationDefinition> Rows(string type) => type switch
    {
        E.Stage => db.Stages,
        E.Grade => db.Grades,
        E.Subject => db.Subjects,
        E.Program => db.Programs,
        _ => db.Structure.Where(_ => false),
    };

    /// <summary>Only grades have a parent (their stage); any other type has nothing below a given id.</summary>
    private static IQueryable<EducationDefinition> UnderParent(string type, IQueryable<EducationDefinition> rows, Guid parentId) =>
        type == E.Grade ? rows.Where(d => ((Grade)d).StageId == parentId) : rows.Where(_ => false);

    private IQueryable<EducationDefinition> Siblings(string type, Guid? parentId) =>
        type == E.Grade
            ? (parentId is { } p ? Rows(type).Where(d => ((Grade)d).StageId == p) : Rows(type).Where(_ => false))
            : (parentId is null ? Rows(type) : Rows(type).Where(_ => false));

    private async Task<Prepared?> PrepareAsync(
        DefinitionTypeSpec spec, EducationDefinition? existing, Guid id, DefinitionInput input, List<FieldError> errors, CancellationToken ct)
    {
        string nameAr = (input.NameAr ?? string.Empty).Trim();
        string nameEn = (input.NameEn ?? string.Empty).Trim();
        CheckText(errors, "nameAr", nameAr, EducationDefinition.NameMaxLength, required: true);
        CheckText(errors, "nameEn", nameEn, EducationDefinition.NameMaxLength, required: true);
        CheckText(errors, "descriptionAr", input.DescriptionAr, EducationDefinition.DescriptionMaxLength, required: false);
        CheckText(errors, "descriptionEn", input.DescriptionEn, EducationDefinition.DescriptionMaxLength, required: false);
        if (input.ChangeNote is { Length: > 500 })
        {
            errors.Add(new FieldError("changeNote", "validation.too_long", "At most 500 characters."));
        }

        await CheckParentAsync(spec, existing, input.ParentId, errors, ct);

        JsonObject? previous = existing is null ? null : AttributesOf(existing);
        NormalizedAttributes attributes = await DefinitionAttributes.NormalizeAsync(spec, input.Attributes, previous, directory, ct);
        errors.AddRange(attributes.Errors);

        Dictionary<string, IReadOnlyList<Guid>> links = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<Guid>> current = existing is Program program ? await CurrentLinksAsync(program.Id, ct) : [];
        foreach ((string name, IReadOnlyList<Guid> targets) in input.Links ?? new Dictionary<string, IReadOnlyList<Guid>>())
        {
            if (spec.Link(name) is not { } link)
            {
                errors.Add(new FieldError($"links.{name}", "validation.unknown", $"Unknown link set '{name}'."));
                continue;
            }

            Guid[] distinct = [.. targets.Distinct()];
            if (distinct.Contains(id))
            {
                errors.Add(new FieldError($"links.{name}", $"{spec.ErrorPrefix}.link_self", "A definition cannot link to itself."));
                continue;
            }

            IReadOnlyList<DefinitionSummary> found = await directory.GetManyAsync(distinct, ct);
            IReadOnlyList<Guid> before = current.GetValueOrDefault(name) ?? [];
            foreach (Guid target in distinct)
            {
                DefinitionSummary? summary = found.FirstOrDefault(f => f.Id == target);
                if (summary is null || !string.Equals(summary.Type, link.TargetType, StringComparison.Ordinal))
                {
                    errors.Add(new FieldError($"links.{name}", "validation.reference_not_found", $"{target} is not a {link.TargetType}."));
                }
                else if (!summary.IsEffectivelyActive && !before.Contains(target))
                {
                    errors.Add(new FieldError($"links.{name}", $"{spec.ErrorPrefix}.link_inactive", $"{summary.Code} is inactive."));
                }
            }

            links[name] = [.. distinct.Order()];
        }

        return errors.Count > 0 ? null : new Prepared(nameAr, nameEn, attributes.Values, links);
    }

    private static void CheckText(List<FieldError> errors, string field, string? value, int max, bool required)
    {
        if (required && string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new FieldError(field, "validation.required", "This field is required."));
        }
        else if (value is not null && value.Trim().Length > max)
        {
            errors.Add(new FieldError(field, "validation.too_long", string.Create(CultureInfo.InvariantCulture, $"At most {max} characters.")));
        }
    }

    private async Task CheckParentAsync(DefinitionTypeSpec spec, EducationDefinition? existing, Guid? parentId, List<FieldError> errors, CancellationToken ct)
    {
        if (parentId is not { } pid)
        {
            if (spec.ParentRequired)
            {
                errors.Add(new FieldError("parentId", "validation.required", "This field is required."));
            }

            return;
        }

        if (spec.ParentTypes.Count == 0)
        {
            errors.Add(new FieldError("parentId", "validation.not_allowed", "This definition type has no parent."));
            return;
        }

        Stage? stage = await db.Stages.AsNoTracking().FirstOrDefaultAsync(s => s.Id == pid, ct);
        if (stage is null)
        {
            errors.Add(new FieldError("parentId", $"{spec.ErrorPrefix}.parent_invalid", "The parent does not exist or is of the wrong type."));
            return;
        }

        if ((existing is null || ParentOf(existing) != pid) && !stage.IsActive)
        {
            errors.Add(new FieldError("parentId", $"{spec.ErrorPrefix}.parent_inactive", "The parent is inactive."));
        }
    }

    private async Task<Error?> NameTakenAsync(DefinitionTypeSpec spec, Guid? id, Guid? parentId, string nameAr, string nameEn, CancellationToken ct)
    {
        string ar = EscapeLike(nameAr);
        string en = EscapeLike(nameEn);
        bool taken = await Siblings(spec.Key, parentId).AnyAsync(d => d.Id != id
            && (EF.Functions.ILike(d.NameAr, ar) || EF.Functions.ILike(d.NameEn, en)), ct);
        return taken ? Error.Conflict($"{spec.ErrorPrefix}.name_taken", "Another definition here already has this name.") : null;
    }

    /// <summary>A stage's recommended age range is guidance (FR-EDU-021) but must be a range.</summary>
    private static ValidationError? StageAgeError(string type, Prepared prepared) =>
        type == E.Stage && Whole(prepared.Attributes["ageMinMonths"]) is { } min
            && Whole(prepared.Attributes["ageMaxMonths"]) is { } max && min > max
            ? new ValidationError([new FieldError("attributes.ageMaxMonths", "validation.out_of_range", "The maximum age must not be below the minimum.")])
            : null;

    internal static void ApplyAttributes(EducationDefinition definition, JsonObject attributes)
    {
        switch (definition)
        {
            case Stage stage:
                stage.SetAges(Whole(attributes["ageMinMonths"]), Whole(attributes["ageMaxMonths"]));
                break;
            case Program program:
                var duration = attributes["duration"] as JsonObject;
                program.SetDetails(
                    attributes["objectives"]?["ar"]?.GetValue<string>(), attributes["objectives"]?["en"]?.GetValue<string>(),
                    attributes["eligibility"]?["ar"]?.GetValue<string>(), attributes["eligibility"]?["en"]?.GetValue<string>(),
                    Whole(duration?["value"]),
                    duration?["unit"]?.GetValue<string>() is { } unit ? Enum.Parse<DurationUnit>(unit) : null);
                program.SetResultLayout(Layout(attributes));
                break;
            case Grade grade:
                grade.SetResultLayout(Layout(attributes));
                break;
        }
    }

    private static ResultLayout? Layout(JsonObject attributes) =>
        attributes["resultLayout"]?.GetValue<string>() is { } layout ? Enum.Parse<ResultLayout>(layout) : null;

    /// <summary>A whole number from a JSON node, whatever CLR type holds it (parsed JSON or a value built in code).</summary>
    private static int? Whole(JsonNode? node) => node is null ? null : (int)node.Deserialize<long>();

    private static JsonObject? Localized(string? ar, string? en)
    {
        if (ar is null && en is null)
        {
            return null;
        }

        JsonObject value = [];
        if (ar is not null)
        {
            value["ar"] = ar;
        }

        if (en is not null)
        {
            value["en"] = en;
        }

        return value;
    }

    private async Task<int> NextSequenceAsync(string type, Guid? parentId, CancellationToken ct) =>
        (await Siblings(type, parentId).MaxAsync(d => (int?)d.Sequence, ct) ?? 0) + 1;

    private async Task RenumberAsync(string type, Guid? parentId, Guid? except, CancellationToken ct)
    {
        if (E.Registry.Get(type) is not { Ordered: true })
        {
            return;
        }

        List<EducationDefinition> siblings = await Siblings(type, parentId).Where(d => d.Id != except).OrderBy(d => d.Sequence).ToListAsync(ct);
        for (int i = 0; i < siblings.Count; i++)
        {
            if (siblings[i].Sequence != i + 1)
            {
                siblings[i].SetSequence(i + 1);
            }
        }
    }

    /// <summary>A program's link sets, every set listed (empty when it has no rows), ids sorted.</summary>
    private async Task<Dictionary<string, IReadOnlyList<Guid>>> CurrentLinksAsync(Guid programId, CancellationToken ct) => new(StringComparer.Ordinal)
    {
        ["stages"] = await db.ProgramStages.AsNoTracking().Where(l => l.ProgramId == programId).Select(l => l.StageId).OrderBy(x => x).ToListAsync(ct),
        ["grades"] = await db.ProgramGrades.AsNoTracking().Where(l => l.ProgramId == programId).Select(l => l.GradeId).OrderBy(x => x).ToListAsync(ct),
        ["subjects"] = await db.ProgramSubjects.AsNoTracking().Where(l => l.ProgramId == programId).Select(l => l.SubjectId).OrderBy(x => x).ToListAsync(ct),
        ["domains"] = await db.ProgramDomains.AsNoTracking().Where(l => l.ProgramId == programId).Select(l => l.DomainId).OrderBy(x => x).ToListAsync(ct),
        ["specializations"] = await db.ProgramSpecializations.AsNoTracking().Where(l => l.ProgramId == programId).Select(l => l.SpecializationId).OrderBy(x => x).ToListAsync(ct),
    };

    /// <summary>Replaces the given link sets (a set left out of the input is kept) and refreshes the audited mirror.</summary>
    private async Task ApplyLinksAsync(Program program, IReadOnlyDictionary<string, IReadOnlyList<Guid>> wanted, CancellationToken ct)
    {
        Dictionary<string, IReadOnlyList<Guid>> current = await CurrentLinksAsync(program.Id, ct);
        Guid p = program.Id;
        foreach ((string name, IReadOnlyList<Guid> targets) in wanted)
        {
            IReadOnlyList<Guid> before = current[name];
            Guid[] removed = [.. before.Except(targets)];
            Guid[] added = [.. targets.Except(before)];
            switch (name)
            {
                case "stages":
                    db.ProgramStages.RemoveRange(db.ProgramStages.Where(l => l.ProgramId == p && removed.Contains(l.StageId)));
                    db.ProgramStages.AddRange(added.Select(t => new ProgramStage { ProgramId = p, StageId = t }));
                    break;
                case "grades":
                    db.ProgramGrades.RemoveRange(db.ProgramGrades.Where(l => l.ProgramId == p && removed.Contains(l.GradeId)));
                    db.ProgramGrades.AddRange(added.Select(t => new ProgramGrade { ProgramId = p, GradeId = t }));
                    break;
                case "subjects":
                    db.ProgramSubjects.RemoveRange(db.ProgramSubjects.Where(l => l.ProgramId == p && removed.Contains(l.SubjectId)));
                    db.ProgramSubjects.AddRange(added.Select(t => new ProgramSubject { ProgramId = p, SubjectId = t }));
                    break;
                case "domains":
                    db.ProgramDomains.RemoveRange(db.ProgramDomains.Where(l => l.ProgramId == p && removed.Contains(l.DomainId)));
                    db.ProgramDomains.AddRange(added.Select(t => new ProgramDomain { ProgramId = p, DomainId = t }));
                    break;
                case "specializations":
                    db.ProgramSpecializations.RemoveRange(db.ProgramSpecializations.Where(l => l.ProgramId == p && removed.Contains(l.SpecializationId)));
                    db.ProgramSpecializations.AddRange(added.Select(t => new ProgramSpecialization { ProgramId = p, SpecializationId = t }));
                    break;
            }

            current[name] = targets;
        }

        program.SetLinks(Mirror(current));
    }

    /// <summary>The audited JSON mirror of a program's link sets: <c>{ "domains": [ids…] }</c>, non-empty sets only, by name.</summary>
    internal static string Mirror(IReadOnlyDictionary<string, IReadOnlyList<Guid>> links)
    {
        JsonObject mirror = [];
        foreach ((string name, IReadOnlyList<Guid> ids) in links.Where(l => l.Value.Count > 0).OrderBy(l => l.Key, StringComparer.Ordinal))
        {
            mirror[name] = new JsonArray([.. ids.Order().Select(g => (JsonNode)JsonValue.Create(g.ToString()))]);
        }

        return mirror.ToJsonString();
    }

    private async Task<IReadOnlyList<UsageCount>> CountUsageAsync(DefinitionTypeSpec spec, Guid id, CancellationToken ct)
    {
        List<UsageCount> all = [];
        foreach (IDefinitionUsageProvider provider in usageProviders)
        {
            all.AddRange(await provider.CountAsync(id, spec.Key, ct));
        }

        return [.. all.Where(u => u.Count > 0).GroupBy(u => u.Kind).Select(g => new UsageCount(g.Key, g.Sum(u => u.Count))).OrderBy(u => u.Kind, StringComparer.Ordinal)];
    }

    private Task<IReadOnlyDictionary<Guid, bool>> EffectiveAsync(IReadOnlyCollection<EducationDefinition> rows, CancellationToken ct) =>
        StructureReads.EffectiveAsync(db, rows, ct);

    private async Task<DefinitionDetails> DetailsAsync(DefinitionTypeSpec spec, EducationDefinition d, CancellationToken ct)
    {
        List<DefinitionSummary> ancestors = [];
        if (d is Grade grade && await db.Stages.AsNoTracking().FirstOrDefaultAsync(s => s.Id == grade.StageId, ct) is { } stage)
        {
            ancestors.Add(Summary(stage, true));
        }

        bool effective = d.IsActive && ancestors.All(a => a.IsActive);
        Dictionary<string, IReadOnlyList<Guid>> links = d is Program ? await CurrentLinksAsync(d.Id, ct) : [];
        IReadOnlyList<DefinitionSummary> targets = await directory.GetManyAsync(links.Values.SelectMany(v => v), ct);
        var byId = targets.ToDictionary(t => t.Id);

        return new DefinitionDetails(
            d.Id, spec.Key, d.Code, d.NameAr, d.NameEn, d.DescriptionAr, d.DescriptionEn, ParentOf(d), ancestors, d.Sequence,
            d.IsActive, effective, JsonElement.Parse(AttributesOf(d).ToJsonString()),
            new Dictionary<string, IReadOnlyList<DefinitionSummary>>(StringComparer.Ordinal),
            links.ToDictionary(l => l.Key, l => (IReadOnlyList<DefinitionSummary>)[.. l.Value.Where(byId.ContainsKey).Select(id => byId[id]).OrderBy(s => s.Code, StringComparer.Ordinal)], StringComparer.Ordinal),
            null, null, null, null, 1, d.CreatedAt, d.CreatedBy, d.Version);
    }

    private static IQueryable<EducationDefinition> Sort(IQueryable<EducationDefinition> rows, string? sort, string type, DefinitionTypeSpec spec)
    {
        bool descending = sort?.StartsWith('-') == true;
        string key = (sort ?? (spec.Ordered ? "sequence" : "code")).TrimStart('-');
        return (key, descending) switch
        {
            ("nameAr", false) => rows.OrderBy(d => d.NameAr).ThenBy(d => d.Code),
            ("nameAr", true) => rows.OrderByDescending(d => d.NameAr).ThenBy(d => d.Code),
            ("nameEn", false) => rows.OrderBy(d => d.NameEn).ThenBy(d => d.Code),
            ("nameEn", true) => rows.OrderByDescending(d => d.NameEn).ThenBy(d => d.Code),
            ("sequence", false) when type == E.Grade => rows.OrderBy(d => ((Grade)d).StageId).ThenBy(d => d.Sequence).ThenBy(d => d.Code),
            ("sequence", true) when type == E.Grade => rows.OrderBy(d => ((Grade)d).StageId).ThenByDescending(d => d.Sequence).ThenBy(d => d.Code),
            ("sequence", false) => rows.OrderBy(d => d.Sequence).ThenBy(d => d.Code),
            ("sequence", true) => rows.OrderByDescending(d => d.Sequence).ThenBy(d => d.Code),
            ("createdAt", false) => rows.OrderBy(d => d.CreatedAt).ThenBy(d => d.Id),
            ("createdAt", true) => rows.OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id),
            (_, true) => rows.OrderByDescending(d => d.Code),
            _ => rows.OrderBy(d => d.Code),
        };
    }

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}

/// <summary>Reads shared with the directory source, which must not depend on the directory itself.</summary>
internal static class StructureReads
{
    /// <summary>Summaries of any Education definitions among <paramref name="ids"/>, with effective status. The stages of the
    /// grades come in the same query.</summary>
    public static async Task<IReadOnlyList<DefinitionSummary>> SummariesAsync(EducationDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        Guid[] wanted = [.. ids];
        List<EducationDefinition> rows = await db.Structure.AsNoTracking()
            .Where(d => wanted.Contains(d.Id) || db.Grades.Any(g => wanted.Contains(g.Id) && g.StageId == d.Id)).ToListAsync(ct);
        HashSet<Guid> inactiveStages = [.. rows.OfType<Stage>().Where(s => !s.IsActive).Select(s => s.Id)];
        return
        [
            .. rows.Where(r => wanted.Contains(r.Id)).Select(r => StructureService.Summary(r, !(r is Grade g && inactiveStages.Contains(g.StageId)))),
        ];
    }

    /// <summary>Effective status (FR-DEF-03): a grade is inactive when its stage is.</summary>
    public static async Task<IReadOnlyDictionary<Guid, bool>> EffectiveAsync(EducationDbContext db, IReadOnlyCollection<EducationDefinition> rows, CancellationToken ct)
    {
        Guid[] stageIds = [.. rows.OfType<Grade>().Select(g => g.StageId).Distinct()];
        HashSet<Guid> inactiveStages = stageIds.Length == 0
            ? []
            : [.. await db.Stages.AsNoTracking().Where(s => stageIds.Contains(s.Id) && s.Status != StructureStatus.Active).Select(s => s.Id).ToListAsync(ct)];
        return rows.ToDictionary(r => r.Id, r => r.IsActive && !(r is Grade g && inactiveStages.Contains(g.StageId)));
    }
}

/// <summary>Education's definitions for <see cref="IDefinitionDirectory"/> (Catalog skills, grade subjects, groups, Staff).</summary>
internal sealed class EducationDefinitionSource(EducationDbContext db) : IDefinitionSource
{
    public string Module => "education";

    public Task<IReadOnlyList<DefinitionSummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        StructureReads.SummariesAsync(db, ids, ct);

    public async Task<DefinitionSummary?> FindAsync(string type, string code, CancellationToken ct = default)
    {
        Guid[] ids = await db.Structure.Where(d => d.Code == code).Select(d => d.Id).ToArrayAsync(ct);
        return (await GetManyAsync(ids, ct)).SingleOrDefault(d => d.Type == type);
    }
}
