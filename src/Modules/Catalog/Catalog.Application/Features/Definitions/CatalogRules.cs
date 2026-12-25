using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Domain;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.Definitions;

/// <summary>
/// Evaluation scale levels (FR-SEC-091…093): 2–10 levels <c>{ value, code, nameAr, nameEn, descriptionAr?,
/// descriptionEn?, meetsMastery }</c>, values strictly increasing, codes unique and never a reserved result state,
/// at least one level meeting mastery. Stored normalized; a change makes a new revision.
/// </summary>
internal sealed class EvaluationScaleRule : IDefinitionRule
{
    public string Type => CatalogDefinitions.EvaluationScale;

    public Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        const string field = "attributes.levels";
        if (context.Attributes["levels"] is not JsonArray levels || levels.Count is < 2 or > 10)
        {
            return Done(DefinitionRuleResult.Field(field, "catalog.evaluation_scales.levels_invalid", "A scale has 2 to 10 levels."));
        }

        JsonArray normalized = [];
        HashSet<string> codes = new(StringComparer.Ordinal);
        long? previous = null;
        bool mastery = false;
        for (int i = 0; i < levels.Count; i++)
        {
            string at = string.Create(CultureInfo.InvariantCulture, $"{field}[{i}]");
            if (levels[i] is not JsonObject level || level["value"] is not JsonValue v || v.GetValueKind() != JsonValueKind.Number
                || !v.TryGetValue(out long value) || LabelInput.Text(level, "code") is not { } rawCode || LabelInput.Text(level, "nameAr") is not { } nameAr
                || LabelInput.Text(level, "nameEn") is not { } nameEn)
            {
                return Done(DefinitionRuleResult.Field(at, "catalog.evaluation_scales.levels_invalid", "Each level needs a whole value, a code and both names."));
            }

            string code = rawCode.ToUpperInvariant();
            if (CatalogDefinitions.ReservedLevelCodes.Contains(code))
            {
                return Done(DefinitionRuleResult.Field(at, "catalog.evaluation_scales.reserved_level",
                    "Not Assessed and Not Applicable are result states, not scale levels."));
            }

            if (!LabelInput.Code().IsMatch(code) || !codes.Add(code) || nameAr.Length > 200 || nameEn.Length > 200)
            {
                return Done(DefinitionRuleResult.Field(at, "catalog.evaluation_scales.levels_invalid", "Level codes are unique (A–Z, 0–9, '-', '_'); names at most 200 characters."));
            }

            if (previous is { } p && value <= p)
            {
                return Done(DefinitionRuleResult.Field(at, "catalog.evaluation_scales.levels_order", "Level values must increase."));
            }

            previous = value;
            bool meets = level["meetsMastery"] is JsonValue m && m.GetValueKind() == JsonValueKind.True;
            mastery |= meets;
            JsonObject clean = new() { ["value"] = value, ["code"] = code, ["nameAr"] = nameAr, ["nameEn"] = nameEn };
            if (LabelInput.Text(level, "descriptionAr") is { } dAr)
            {
                clean["descriptionAr"] = dAr.Length > 2000 ? dAr[..2000] : dAr;
            }

            if (LabelInput.Text(level, "descriptionEn") is { } dEn)
            {
                clean["descriptionEn"] = dEn.Length > 2000 ? dEn[..2000] : dEn;
            }

            clean["meetsMastery"] = meets;
            normalized.Add(clean);
        }

        if (!mastery)
        {
            return Done(DefinitionRuleResult.Field(field, "catalog.evaluation_scales.mastery_required", "Mark at least one level as meeting mastery."));
        }

        context.Attributes["levels"] = normalized;
        return Done(DefinitionRuleResult.Ok);
    }

    private static Task<DefinitionRuleResult> Done(DefinitionRuleResult r) => Task.FromResult(r);
}

/// <summary>
/// Sub-types of a medical diagnosis: labels <c>{ code, nameAr, nameEn }</c> in the order given, codes unique within the
/// diagnosis. Anything else sent with a sub-type (a cut-off value) is not stored.
/// </summary>
internal sealed class MedicalDiagnosisRule : IDefinitionRule
{
    private const int MaxSubtypes = 50;

    public string Type => CatalogDefinitions.MedicalDiagnosis;

    public Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default) =>
        Task.FromResult(Validate(context.Attributes));

    private static DefinitionRuleResult Validate(JsonObject attributes)
    {
        const string field = "attributes.subtypes";
        if (attributes["subtypes"] is not { } node)
        {
            return DefinitionRuleResult.Ok;
        }

        if (node is not JsonArray subtypes || subtypes.Count > MaxSubtypes)
        {
            return Invalid(field, $"Sub-types are a list of at most {MaxSubtypes}.");
        }

        JsonArray normalized = [];
        HashSet<string> codes = new(StringComparer.Ordinal);
        for (int i = 0; i < subtypes.Count; i++)
        {
            string at = string.Create(CultureInfo.InvariantCulture, $"{field}[{i}]");
            if (subtypes[i] is not JsonObject subtype || LabelInput.Text(subtype, "code") is not { } rawCode
                || LabelInput.Text(subtype, "nameAr") is not { } nameAr || LabelInput.Text(subtype, "nameEn") is not { } nameEn)
            {
                return Invalid(at, "Each sub-type needs a code and both names.");
            }

            string code = rawCode.ToUpperInvariant();
            if (!LabelInput.Code().IsMatch(code) || !codes.Add(code)
                || nameAr.Length > ReferenceDefinition.NameMaxLength || nameEn.Length > ReferenceDefinition.NameMaxLength)
            {
                return Invalid(at, "Sub-type codes are unique (A–Z, 0–9, '-', '_'); names at most 200 characters.");
            }

            normalized.Add(new JsonObject { ["code"] = code, ["nameAr"] = nameAr, ["nameEn"] = nameEn });
        }

        attributes["subtypes"] = normalized;
        return DefinitionRuleResult.Ok;
    }

    private static DefinitionRuleResult Invalid(string field, string detail) =>
        DefinitionRuleResult.Field(field, "catalog.medical_diagnoses.subtypes_invalid", detail);
}

/// <summary>
/// Measurement methods (FR-SEC-090): the dimension follows the kind; scale-based kinds need a scale (of the same
/// dimension for level kinds) and quantitative kinds must not have one; quantitative kinds take a unit that fits.
/// </summary>
internal sealed class MeasurementMethodRule(CatalogDbContext db) : IDefinitionRule
{
    private static readonly Dictionary<string, string[]> UnitsByKind = new(StringComparer.Ordinal)
    {
        ["Percentage"] = ["Percent"],
        ["Frequency"] = ["Count"],
        ["Duration"] = ["Seconds", "Minutes"],
        ["TrialBased"] = ["Trials"],
        ["TaskCompletion"] = ["Steps", "Percent"],
        ["ResponseTime"] = ["Seconds", "Minutes"],
    };

    public string Type => CatalogDefinitions.MeasurementMethod;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        JsonObject a = context.Attributes;
        string kind = a["kind"]!.GetValue<string>();
        string dimension = kind == "IndependenceLevel" ? "Independence" : "Achievement";
        a["dimension"] = dimension;
        List<SharedKernel.FieldError> errors = [];

        bool scaleKind = CatalogDefinitions.ScaleKinds.Contains(kind);
        if (scaleKind)
        {
            a.Remove("unit");
            a.Remove("min");
            a.Remove("max");
            if (a["scale"]?.GetValue<string>() is not { } scaleId)
            {
                errors.Add(new("attributes.scale", "validation.required", "This kind of method needs an evaluation scale."));
            }
            else if (kind is "AchievementLevel" or "IndependenceLevel"
                     && await ScaleDimensionAsync(Guid.Parse(scaleId), ct) is { } scaleDimension && scaleDimension != dimension)
            {
                errors.Add(new("attributes.scale", "catalog.measurement_methods.scale_dimension", $"Choose an {dimension.ToLowerInvariant()} scale."));
            }

            return new DefinitionRuleResult(errors);
        }

        if (a["scale"] is not null)
        {
            errors.Add(new("attributes.scale", "validation.not_allowed", "Only level, binary and rating methods use a scale."));
        }

        string[] units = UnitsByKind[kind];
        if (units.Length == 1)
        {
            a["unit"] = units[0];
        }
        else if (a["unit"]?.GetValue<string>() is not { } unit || !units.Contains(unit))
        {
            errors.Add(new("attributes.unit", "validation.invalid", $"One of: {string.Join(", ", units)}."));
        }

        if (a["min"]?.GetValue<decimal>() is { } min && a["max"]?.GetValue<decimal>() is { } max && min > max)
        {
            errors.Add(new("attributes.max", "validation.out_of_range", "The maximum must not be below the minimum."));
        }

        return new DefinitionRuleResult(errors);
    }

    private async Task<string?> ScaleDimensionAsync(Guid id, CancellationToken ct) =>
        await db.Definitions.AsNoTracking().Where(d => d.Id == id).Select(d => d.Attributes).FirstOrDefaultAsync(ct) is { } json
            ? DefinitionAttributes.Parse(json)["dimension"]?.GetValue<string>()
            : null;
}

/// <summary>
/// Skills (FR-SEC-070…075): the developmental level belongs to the skill's domain, prerequisites never form a cycle,
/// and the suggested mastery criteria are <c>{ text: { ar, en }, methodId?, target? }</c> with a text when any part
/// is set.
/// </summary>
internal sealed class SkillRule(CatalogDbContext db) : IDefinitionRule
{
    public string Type => CatalogDefinitions.Skill;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        List<SharedKernel.FieldError> errors = [];
        JsonObject a = context.Attributes;

        if (a["developmentalLevel"]?.GetValue<string>() is { } levelId && context.ParentId is { } categoryId)
        {
            Guid? domain = await CatalogTree.DomainOfAsync(db, categoryId, ct);
            Guid? levelDomain = await db.Definitions.AsNoTracking().Where(d => d.Id == Guid.Parse(levelId)).Select(d => d.ParentId).FirstOrDefaultAsync(ct);
            if (domain != levelDomain)
            {
                errors.Add(new("attributes.developmentalLevel", "catalog.skills.level_domain", "Choose a level of the skill's own domain."));
            }
        }

        if (a["mastery"] is { } mastery)
        {
            if (mastery is not JsonObject m || m.Any(p => p.Key is not ("text" or "methodId" or "target")))
            {
                errors.Add(new("attributes.mastery", "validation.invalid", "Mastery criteria are { text, methodId, target }."));
            }
            else
            {
                JsonObject clean = [];
                if (m["text"] is JsonObject text)
                {
                    JsonObject t = [];
                    foreach (string lang in new[] { "ar", "en" })
                    {
                        if (text[lang] is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetValue<string>()))
                        {
                            string s = v.GetValue<string>().Trim();
                            t[lang] = s.Length > 2000 ? s[..2000] : s;
                        }
                    }

                    if (t.Count > 0)
                    {
                        clean["text"] = t;
                    }
                }

                if (m["methodId"] is JsonValue mv && mv.GetValueKind() == JsonValueKind.String && Guid.TryParse(mv.GetValue<string>(), out Guid methodId))
                {
                    if (await context.Directory.GetAsync(methodId, ct) is not { Type: CatalogDefinitions.MeasurementMethod })
                    {
                        errors.Add(new("attributes.mastery.methodId", "validation.reference_not_found", "Choose a measurement method."));
                    }

                    clean["methodId"] = methodId.ToString();
                }

                if (m["target"] is JsonObject target && target.Count > 0)
                {
                    clean["target"] = target.DeepClone();
                }

                if (clean.Count > 0 && clean["text"] is null)
                {
                    errors.Add(new("attributes.mastery.text", "validation.required", "Describe the mastery criteria."));
                }

                if (clean.Count == 0)
                {
                    a.Remove("mastery");
                }
                else
                {
                    a["mastery"] = clean;
                }
            }
        }

        if (context.Links.TryGetValue("prerequisites", out IReadOnlyList<Guid>? prerequisites) && prerequisites.Count > 0
            && await CycleAsync(context.Id, prerequisites, ct))
        {
            errors.Add(new("links.prerequisites", "catalog.skills.prerequisite_cycle", "These prerequisites would make the skill depend on itself."));
        }

        return new DefinitionRuleResult(errors);
    }

    /// <summary>Whether following prerequisites from <paramref name="start"/> leads back to <paramref name="skillId"/>.</summary>
    private async Task<bool> CycleAsync(Guid skillId, IReadOnlyList<Guid> start, CancellationToken ct)
    {
        HashSet<Guid> seen = [];
        List<Guid> frontier = [.. start];
        while (frontier.Count > 0)
        {
            if (frontier.Contains(skillId))
            {
                return true;
            }

            Guid[] ids = [.. frontier.Where(seen.Add)];
            if (ids.Length == 0)
            {
                return false;
            }

            frontier = await db.DefinitionLinks.AsNoTracking().Where(l => l.Name == "prerequisites" && ids.Contains(l.SourceId))
                .Select(l => l.TargetId).ToListAsync(ct);
        }

        return false;
    }
}

/// <summary>A level's recommended skills belong to its domain (FR-SEC-060).</summary>
internal sealed class DevelopmentalLevelRule(CatalogDbContext db) : IDefinitionRule
{
    public string Type => CatalogDefinitions.DevelopmentalLevel;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        if (!context.Links.TryGetValue("recommendedSkills", out IReadOnlyList<Guid>? skills) || skills.Count == 0 || context.ParentId is not { } domain)
        {
            return DefinitionRuleResult.Ok;
        }

        foreach (Guid skill in skills)
        {
            Guid? category = await db.Definitions.AsNoTracking().Where(d => d.Id == skill).Select(d => d.ParentId).FirstOrDefaultAsync(ct);
            if (category is null || await CatalogTree.DomainOfAsync(db, category.Value, ct) != domain)
            {
                return DefinitionRuleResult.Field("links.recommendedSkills", "catalog.developmental_levels.skill_domain", "Recommend skills of this level's domain only.");
            }
        }

        return DefinitionRuleResult.Ok;
    }
}

/// <summary>An assessment type is either on demand or has a recommended frequency, not both.</summary>
internal sealed class AssessmentTypeRule : IDefinitionRule
{
    public string Type => CatalogDefinitions.AssessmentType;

    public Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        if (context.Attributes["onDemand"]?.GetValue<bool>() == true)
        {
            context.Attributes.Remove("frequency");
        }

        return Task.FromResult(DefinitionRuleResult.Ok);
    }
}

/// <summary>The two session defaults of a service pre-fill the IEP together, so it has both or neither.</summary>
internal sealed class ServiceRule : IDefinitionRule
{
    public string Type => CatalogDefinitions.Service;

    public Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        bool hasMinutes = context.Attributes["sessionMinutes"] is not null;
        bool hasPerWeek = context.Attributes["sessionsPerWeek"] is not null;
        return Task.FromResult(hasMinutes == hasPerWeek ? DefinitionRuleResult.Ok : DefinitionRuleResult.Field(
            $"attributes.{(hasMinutes ? "sessionsPerWeek" : "sessionMinutes")}", "validation.required", "Give both session defaults, or neither."));
    }
}

/// <summary>A skill category stays in its domain's tree: a category may move to another domain only while no skill
/// below it is used elsewhere (FR-SEC-050).</summary>
internal sealed class SkillCategoryRule(CatalogDbContext db, IEnumerable<IDefinitionUsageProvider> usage) : IDefinitionRule
{
    public string Type => CatalogDefinitions.SkillCategory;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        if (context.Existing is not { ParentId: { } oldParent } || context.ParentId is not { } newParent || oldParent == newParent)
        {
            return DefinitionRuleResult.Ok;
        }

        if (await CatalogTree.DomainOfAsync(db, oldParent, ct) == await CatalogTree.DomainOfAsync(db, newParent, ct))
        {
            return DefinitionRuleResult.Ok;
        }

        HashSet<Guid> below = await EffectiveStatus.DescendantsAsync(db.Definitions, context.Id, ct);
        Guid[] ids = [.. below];
        List<Guid> skills = await db.Definitions.AsNoTracking().Where(d => d.Type == CatalogDefinitions.Skill && ids.Contains(d.Id)).Select(d => d.Id).ToListAsync(ct);
        foreach (Guid skill in skills)
        {
            foreach (IDefinitionUsageProvider provider in usage)
            {
                if ((await provider.CountAsync(skill, CatalogDefinitions.Skill, ct)).Any(u => u.Count > 0))
                {
                    return DefinitionRuleResult.Fail(CatalogErrors.SkillCategoryInUse);
                }
            }
        }

        return DefinitionRuleResult.Ok;
    }
}

/// <summary>Reads the labels (<c>code</c>, <c>nameAr</c>, <c>nameEn</c> and texts) inside a definition's attribute lists.</summary>
internal static partial class LabelInput
{
    [GeneratedRegex("^[A-Z0-9_-]{1,30}$")]
    public static partial Regex Code();

    /// <summary>The trimmed text, or null when it is missing, blank or not a text.</summary>
    public static string? Text(JsonObject o, string name) =>
        o[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetValue<string>())
            ? v.GetValue<string>().Trim()
            : null;
}

internal static class CatalogTree
{
    /// <summary>The domain above a skill category (or the domain itself).</summary>
    public static async Task<Guid?> DomainOfAsync(CatalogDbContext db, Guid id, CancellationToken ct)
    {
        Guid? current = id;
        for (int guard = 0; current is { } at && guard < 16; guard++)
        {
            var row = await db.Definitions.AsNoTracking().Where(d => d.Id == at).Select(d => new { d.Type, d.ParentId }).FirstOrDefaultAsync(ct);
            if (row is null)
            {
                return null;
            }

            if (row.Type == CatalogDefinitions.Domain)
            {
                return at;
            }

            current = row.ParentId;
        }

        return null;
    }
}
