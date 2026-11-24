using BuildingBlocks.Definitions;
using Education.Contracts;
using SharedKernel;

namespace Education.Application.Features.Definitions;

/// <summary>A stage's recommended age range is guidance (FR-EDU-021) but must be a range.</summary>
internal sealed class StageRule : IDefinitionRule
{
    public string Type => EducationDefinitions.Stage;

    public Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default) =>
        Task.FromResult(context.Attributes["ageMinMonths"]?.GetValue<long>() is { } min && context.Attributes["ageMaxMonths"]?.GetValue<long>() is { } max && min > max
            ? DefinitionRuleResult.Field("attributes.ageMaxMonths", "validation.out_of_range", "The maximum age must not be below the minimum.")
            : DefinitionRuleResult.Ok);
}

/// <summary>A grade moves to another stage only while nothing references it (FR-EDU-030).</summary>
internal sealed class GradeRule(IEnumerable<IDefinitionUsageProvider> usage) : IDefinitionRule
{
    public string Type => EducationDefinitions.Grade;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        if (context.Existing is not { } grade || grade.ParentId == context.ParentId)
        {
            return DefinitionRuleResult.Ok;
        }

        foreach (IDefinitionUsageProvider provider in usage)
        {
            if ((await provider.CountAsync(grade.Id, EducationDefinitions.Grade, ct)).Any(u => u.Count > 0))
            {
                return DefinitionRuleResult.Fail(Error.Conflict("education.grades.in_use", "A grade in use cannot move to another stage."));
            }
        }

        return DefinitionRuleResult.Ok;
    }
}
