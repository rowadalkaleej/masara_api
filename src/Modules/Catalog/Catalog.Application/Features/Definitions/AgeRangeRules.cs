using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using Catalog.Contracts;
using Catalog.Contracts.Objectives;
using Catalog.Domain;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using A = Catalog.Contracts.CatalogAttributes;

namespace Catalog.Application.Features.Definitions;

/// <summary>
/// Age ranges: two active ones never overlap, and gaps are allowed. When the end of a range moves, the next one keeps
/// touching it: its start moves along, saved and audited with the edit. The next one never disappears that way, so an end
/// moved past it is an overlap. An inactive range is on nobody's way and nothing is on its way, until it is made active
/// again.
/// </summary>
internal sealed class AgeRangeRule(CatalogDbContext db) : IDefinitionRule
{
    /// <summary>Any number does, as long as every change of the ruler takes the same lock.</summary>
    private const long RulerLock = 4_131_000_131;

    public string Type => CatalogDefinitions.AgeRange;

    public async Task<DefinitionRuleResult> ValidateAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        var given = AgeSpan.Of(context.Attributes);
        if (given.End <= given.Start)
        {
            return DefinitionRuleResult.Field("attributes.endMonths", "validation.out_of_range", "The end must be after the start.");
        }

        if (context.Existing is { IsActive: false })
        {
            return DefinitionRuleResult.Ok;
        }

        Dictionary<ReferenceDefinition, AgeSpan> others = await OtherActiveAsync(context.Id, ct);
        ReferenceDefinition? next = context.Existing is { } existing ? NextOf(AgeSpan.Of(existing), given, others) : null;
        if (next is not null)
        {
            others[next] = others[next] with { Start = given.End };
        }

        ReferenceDefinition? overlapping = others.Keys.FirstOrDefault(o => others[o].Overlaps(given)
            || next is not null && o != next && others[o].Overlaps(others[next]));
        if (overlapping is not null)
        {
            return DefinitionRuleResult.Fail(Overlap(overlapping));
        }

        return DefinitionRuleResult.Ok;
    }

    /// <summary>Moves the start of the next range along.</summary>
    public async Task ApplyAsync(DefinitionRuleContext context, CancellationToken ct = default)
    {
        if (context.Existing is { IsActive: true } existing)
        {
            var given = AgeSpan.Of(context.Attributes);
            NextOf(AgeSpan.Of(existing), given, await OtherActiveAsync(context.Id, ct))?.SetAttribute(A.StartMonths, given.End);
        }
    }

    public async Task<Error?> CheckStatusAsync(ReferenceDefinition definition, bool active, CancellationToken ct = default)
    {
        if (!active)
        {
            return null;
        }

        var span = AgeSpan.Of(definition);
        Dictionary<ReferenceDefinition, AgeSpan> others = await OtherActiveAsync(definition.Id, ct);
        return others.Keys.FirstOrDefault(o => others[o].Overlaps(span)) is { } overlapping ? Overlap(overlapping) : null;
    }

    /// <summary>The range that starts where this one ended, when there is still room for it after the move.</summary>
    private static ReferenceDefinition? NextOf(AgeSpan before, AgeSpan after, Dictionary<ReferenceDefinition, AgeSpan> others) =>
        after.End == before.End ? null : others.Keys.FirstOrDefault(o => others[o].Start == before.End && after.End < others[o].End);

    /// <summary>Two maintainers who change the ruler at the same time are checked one after the other.</summary>
    private async Task<Dictionary<ReferenceDefinition, AgeSpan>> OtherActiveAsync(Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({RulerLock})", ct);
        return await db.Definitions.Where(d => d.Type == CatalogDefinitions.AgeRange && d.Status == DefinitionStatus.Active && d.Id != id)
            .ToDictionaryAsync(d => d, AgeSpan.Of, ct);
    }

    private static Error Overlap(ReferenceDefinition other) =>
        CatalogErrors.AgeRangesOverlap.WithExtension("overlaps", new EntryName(other.Id, other.Code, other.NameAr, other.NameEn));
}

/// <summary>Ages in months, from the start up to the end, the end not included.</summary>
internal readonly record struct AgeSpan(long Start, long End)
{
    public static AgeSpan Of(ReferenceDefinition ageRange) => Of(DefinitionAttributes.Parse(ageRange.Attributes));

    public static AgeSpan Of(JsonObject attributes) => new(attributes[A.StartMonths]!.GetValue<long>(), attributes[A.EndMonths]!.GetValue<long>());

    public bool Holds(long age) => Start <= age && age < End;

    public bool Overlaps(AgeSpan other) => Start < other.End && other.Start < End;
}
