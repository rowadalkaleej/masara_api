using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Domain;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Definitions;

/// <summary>
/// IEP templates: a length in months says how many, and one to the end of the academic year does not. The standard template
/// is edited like the others, and stays active and linked to no Age range, because every IEP falls back on it. It is never
/// deleted.
/// A template unlinked from an Age range is no longer marked as its default: the mark goes with the edit.
/// </summary>
internal sealed class IepTemplateRule(CatalogDbContext db) : IDefinitionRule
{
    public string Type => CatalogDefinitions.IepTemplate;

    public Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        JsonObject attributes = context.Attributes;
        List<FieldError> errors = [];
        bool inMonths = attributes[A.Length]!.GetValue<string>() == CatalogDefinitions.LengthInMonths;
        if (attributes[A.LengthMonths] is null == inMonths)
        {
            errors.Add(inMonths
                ? new("attributes.lengthMonths", "validation.required", "Say how many months the IEP is.")
                : new("attributes.lengthMonths", "validation.not_allowed", "An IEP to the end of the academic year has no number of months."));
        }

        if (!ObjectiveRule.IsMasteryRule(attributes[A.MasteryRule]!))
        {
            errors.Add(ObjectiveRule.InvalidMasteryRule);
        }

        if (IsStandard(context.Existing) && AgeRangesOf(context).Count > 0)
        {
            errors.Add(new($"links.{CatalogDefinitions.AgeRangeLinks}", "catalog.iep_templates.standard_fits_every_age",
                "The standard template is for every age. Link another template to the Age range."));
        }

        attributes[A.GuardianSees] ??= new JsonArray();
        return Task.FromResult(new DefinitionRuleResult(errors));
    }

    /// <summary>Takes the default mark off the Age ranges the template is no longer linked to.</summary>
    public async Task ApplyAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        IReadOnlyList<Guid> ageRanges = AgeRangesOf(context);
        db.DefaultTemplates.RemoveRange(await db.DefaultTemplates.Where(m => m.TemplateId == context.Id && !ageRanges.Contains(m.AgeRangeId)).ToListAsync(ct));
    }

    public Task<Error?> CheckStatusAsync(ReferenceDefinition definition, bool active, CancellationToken ct = default) =>
        Task.FromResult(!active && IsStandard(definition)
            ? CatalogErrors.StandardTemplateAlwaysActive
            : null);

    public Error? CheckDelete(ReferenceDefinition definition) => IsStandard(definition) ? CatalogErrors.StandardTemplateNotDeleted : null;

    private static IReadOnlyList<Guid> AgeRangesOf(DefinitionRuleContext context) => context.Links.GetValueOrDefault(CatalogDefinitions.AgeRangeLinks) ?? [];

    private static bool IsStandard(ReferenceDefinition? template) => template is { Code: CatalogDefinitions.StandardTemplateCode };
}
