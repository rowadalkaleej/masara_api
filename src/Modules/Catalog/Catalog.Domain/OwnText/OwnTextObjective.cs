using SharedKernel;

namespace Catalog.Domain.OwnText;

/// <summary>What the Head Supervisor decided about an own text.</summary>
internal enum OwnTextDecision
{
    AddAsIs = 0,
    EditAndAdd = 1,
    KeepOnIepOnly = 2,
}

/// <summary>
/// An objective a care team member wrote and a Supervisor approved for one IEP. It waits here until the Head Supervisor
/// decides whether it joins the catalog, and the row stays after that, so that it never waits again. The wording is the one
/// handed over and never changes: an edited one is on the catalog objective.
/// </summary>
internal sealed class OwnTextObjective : IAuditable
{
    private OwnTextObjective()
    {
    }

    /// <summary>The id of the Pending objective.</summary>
    public Guid Id { get; private set; }

    public Guid IepId { get; private set; }

    /// <summary>The skill item of the weak point it was written for.</summary>
    public Guid SkillItemId { get; private set; }

    public string? PerformanceAr { get; private set; }
    public string? PerformanceEn { get; private set; }
    public string? ConditionAr { get; private set; }
    public string? ConditionEn { get; private set; }
    public string? CriterionAr { get; private set; }
    public string? CriterionEn { get; private set; }

    public DateTimeOffset ApprovedAt { get; private set; }

    /// <summary>Null while it waits.</summary>
    public OwnTextDecision? Decision { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }
    public Guid? DecidedBy { get; private set; }

    /// <summary>The catalog objective made from it.</summary>
    public Guid? ObjectiveId { get; private set; }

    public uint Version { get; private set; }

    internal static OwnTextObjective Create(
        Guid pendingObjectiveId, Guid iepId, Guid skillItemId, (string? Ar, string? En) performance, (string? Ar, string? En) condition,
        (string? Ar, string? En) criterion, DateTimeOffset approvedAt) => new()
    {
        Id = pendingObjectiveId,
        IepId = iepId,
        SkillItemId = skillItemId,
        PerformanceAr = performance.Ar,
        PerformanceEn = performance.En,
        ConditionAr = condition.Ar,
        ConditionEn = condition.En,
        CriterionAr = criterion.Ar,
        CriterionEn = criterion.En,
        ApprovedAt = approvedAt,
    };

    /// <summary>Once: a decision is never taken back or replaced.</summary>
    internal Result Decide(OwnTextDecision decision, Guid? objectiveId, DateTimeOffset now, Guid? by)
    {
        if (Decision is not null)
        {
            return CatalogErrors.OwnTextAlreadyDecided;
        }

        Decision = decision;
        ObjectiveId = objectiveId;
        DecidedAt = now;
        DecidedBy = by;
        return Result.Success();
    }
}
