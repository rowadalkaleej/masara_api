using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Catalog.Application.Features.Definitions;

/// <summary>
/// IEP templates: a length in months says how many, and one to the end of the academic year does not. The standard template
/// is edited like the others, and stays active and linked to no Age range, because every IEP falls back on it.
/// A template unlinked from an Age range is no longer marked as its default: the mark goes with the edit.
/// </summary>
internal sealed class IepTemplateRule(CatalogDbContext db) : IDefinitionRule
{
    public string Type => CatalogDefinitions.IepTemplate;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        JsonObject attributes = context.Attributes;
        List<FieldError> errors = [];
        bool inMonths = attributes["length"]!.GetValue<string>() == CatalogDefinitions.LengthInMonths;
        if (attributes["lengthMonths"] is null == inMonths)
        {
            errors.Add(inMonths
                ? new("attributes.lengthMonths", "validation.required", "Say how many months the IEP is.")
                : new("attributes.lengthMonths", "validation.not_allowed", "An IEP to the end of the academic year has no number of months."));
        }

        if (!ObjectiveRule.IsMasteryRule(attributes["masteryRule"]!))
        {
            errors.Add(ObjectiveRule.InvalidMasteryRule);
        }

        IReadOnlyList<Guid> ageRanges = context.Links.GetValueOrDefault(CatalogDefinitions.AgeRangeLinks) ?? [];
        if (IsStandard(context.Existing) && ageRanges.Count > 0)
        {
            errors.Add(new($"links.{CatalogDefinitions.AgeRangeLinks}", "catalog.iep_templates.standard_fits_every_age",
                "The standard template is for every age. Link another template to the Age range."));
        }

        attributes["guardianSees"] ??= new JsonArray();
        if (errors.Count == 0)
        {
            db.DefaultTemplates.RemoveRange(await db.DefaultTemplates.Where(m => m.TemplateId == context.Id && !ageRanges.Contains(m.AgeRangeId)).ToListAsync(ct));
        }

        return new DefinitionRuleResult(errors);
    }

    public Task<Error?> CheckStatusAsync(ReferenceDefinition definition, bool active, CancellationToken ct = default) =>
        Task.FromResult(!active && IsStandard(definition)
            ? Error.Conflict("catalog.iep_templates.standard_always_active", "The standard template is always active: every IEP falls back on it.")
            : null);

    private static bool IsStandard(ReferenceDefinition? template) => template is { Code: CatalogDefinitions.StandardTemplateCode };
}
