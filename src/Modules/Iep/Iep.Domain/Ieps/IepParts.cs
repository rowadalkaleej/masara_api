using SharedKernel;

namespace Iep.Domain.Ieps;

internal sealed record BilingualText(string? Ar, string? En);

/// <summary>A goal of an IEP (glossary: Goal): one domain, with one subject when the domain is Academic. It has no wording of
/// its own.</summary>
internal sealed class IepGoal : IAuditable
{
    private IepGoal()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid DomainId { get; private set; }
    public string DomainCode { get; private set; } = string.Empty;
    public string DomainNameAr { get; private set; } = string.Empty;
    public string DomainNameEn { get; private set; } = string.Empty;

    /// <summary>Null on a goal of another domain, and on an Academic one until an objective gives it a subject.</summary>
    public Guid? SubjectId { get; private set; }
    public string? SubjectCode { get; private set; }
    public string? SubjectNameAr { get; private set; }
    public string? SubjectNameEn { get; private set; }

    public PickedEntry Domain => new(DomainId, DomainCode, DomainNameAr, DomainNameEn);

    public PickedEntry? Subject => SubjectId is { } id ? new PickedEntry(id, SubjectCode!, SubjectNameAr!, SubjectNameEn!) : null;

    /// <summary>What the history calls it: the domain, and the subject when it has one.</summary>
    public IepValue Name => Subject is { } subject
        ? new IepValue(null, $"{DomainNameAr} - {subject.NameAr}", $"{DomainNameEn} - {subject.NameEn}")
        : IepValue.Of(Domain);

    public static IepGoal Of(Guid iepId, PickedEntry domain, PickedEntry? subject) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        DomainId = domain.Id,
        DomainCode = domain.Code,
        DomainNameAr = domain.NameAr,
        DomainNameEn = domain.NameEn,
        SubjectId = subject?.Id,
        SubjectCode = subject?.Code,
        SubjectNameAr = subject?.NameAr,
        SubjectNameEn = subject?.NameEn,
    };
}

/// <summary>How an item was measured in the diagnosis. Stored by name; the names are those of the catalog.</summary>
internal enum PointType
{
    Rating,
    Quantity,
    YesNo,
}

/// <summary>An item of the approved diagnosis that goes into the IEP.</summary>
/// <param name="Direction">Only of a quantity, like the unit and the target; as in the catalog.</param>
/// <param name="IsYes">Only of a yes or no item.</param>
/// <param name="ScoredOn">The day its section was signed.</param>
/// <param name="AuthorId">Who signed the section.</param>
internal sealed record AssessedItem(
    Guid SkillItemId, string NameAr, string NameEn, PointType Type, BilingualText? Unit, decimal? Target, string? Direction, int? Rating, decimal? Value,
    bool? IsYes, DateOnly? ScoredOn, bool IsStrength, int? Priority, Guid AuthorId);

/// <summary>A weak point or a strength that the diagnosis decided to add to the IEP, with the objective that covers it.</summary>
internal sealed class IepPoint : IAuditable
{
    private IepPoint()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }

    /// <summary>Says its domain, and its subject.</summary>
    public Guid GoalId { get; private set; }

    /// <summary>Null while no objective covers it.</summary>
    public Guid? ObjectiveId { get; private set; }
    public Guid SkillItemId { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public PointType Type { get; private set; }
    public string? UnitAr { get; private set; }
    public string? UnitEn { get; private set; }
    public decimal? Target { get; private set; }
    public string? Direction { get; private set; }

    [AuditIgnore]
    public int? Rating { get; private set; }

    [AuditIgnore]
    public decimal? Value { get; private set; }

    [AuditIgnore]
    public bool? IsYes { get; private set; }
    public DateOnly? ScoredOn { get; private set; }

    [AuditIgnore]
    public bool IsStrength { get; private set; }

    /// <summary>1 comes first. A strength can have none.</summary>
    [AuditIgnore]
    public int? Priority { get; private set; }
    public Guid AuthorId { get; private set; }

    /// <summary>From 0 to 100, as the diagnosis counts it: a rating times 10, yes 100, no 0. Null for a quantity, whose value
    /// says nothing without its unit.</summary>
    public decimal? Percentage => this switch
    {
        { Type: PointType.Rating } => Rating * 10,
        { IsYes: true } => 100,
        { IsYes: false } => 0,
        _ => null,
    };

    public static IepPoint Of(Guid iepId, Guid goalId, AssessedItem item) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        GoalId = goalId,
        SkillItemId = item.SkillItemId,
        NameAr = item.NameAr,
        NameEn = item.NameEn,
        Type = item.Type,
        UnitAr = item.Unit?.Ar,
        UnitEn = item.Unit?.En,
        Target = item.Target,
        Direction = item.Direction,
        Rating = item.Rating,
        Value = item.Value,
        IsYes = item.IsYes,
        ScoredOn = item.ScoredOn,
        IsStrength = item.IsStrength,
        Priority = item.Priority,
        AuthorId = item.AuthorId,
    };

    /// <summary>The same point on another IEP of the student. No objective covers it there yet.</summary>
    public IepPoint CopyTo(Guid iepId, Guid goalId) => Of(iepId, goalId, new AssessedItem(
        SkillItemId, NameAr, NameEn, Type, UnitAr is null && UnitEn is null ? null : new BilingualText(UnitAr, UnitEn), Target, Direction, Rating, Value, IsYes,
        ScoredOn, IsStrength, Priority, AuthorId));

    /// <param name="objectiveId">Null when none covers it any more.</param>
    public void CoverWith(Guid? objectiveId) => ObjectiveId = objectiveId;

    public void MoveTo(IepGoal goal) => GoalId = goal.Id;

    /// <summary>The names, a line for each; null without points.</summary>
    public static IepValue? NamesOf(IReadOnlyList<IepPoint> points) => points.Count == 0
        ? null
        : new IepValue(null, string.Join('\n', points.Select(p => p.NameAr)), string.Join('\n', points.Select(p => p.NameEn)));
}

/// <summary>What the student can do now in one domain. It starts from the diagnosis.</summary>
internal sealed class PresentLevel : IAuditable
{
    private PresentLevel()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid DomainId { get; private set; }
    public string DomainCode { get; private set; } = string.Empty;
    public string DomainNameAr { get; private set; } = string.Empty;
    public string DomainNameEn { get; private set; } = string.Empty;

    [AuditIgnore]
    public string? StrengthsAr { get; private set; }

    [AuditIgnore]
    public string? StrengthsEn { get; private set; }

    [AuditIgnore]
    public string? NeedsAr { get; private set; }

    [AuditIgnore]
    public string? NeedsEn { get; private set; }

    public PickedEntry Domain => new(DomainId, DomainCode, DomainNameAr, DomainNameEn);

    public static PresentLevel Of(Guid iepId, PickedEntry domain, BilingualText strengths, BilingualText needs) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        DomainId = domain.Id,
        DomainCode = domain.Code,
        DomainNameAr = domain.NameAr,
        DomainNameEn = domain.NameEn,
        StrengthsAr = strengths.Ar,
        StrengthsEn = strengths.En,
        NeedsAr = needs.Ar,
        NeedsEn = needs.En,
    };

    /// <returns>What changed: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> Change(BilingualText strengths, BilingualText needs)
    {
        (string Field, BilingualText Before, BilingualText After)[] texts =
        [
            ("strengths", new BilingualText(StrengthsAr, StrengthsEn), strengths),
            ("needs", new BilingualText(NeedsAr, NeedsEn), needs),
        ];
        (StrengthsAr, StrengthsEn, NeedsAr, NeedsEn) = (strengths.Ar, strengths.En, needs.Ar, needs.En);
        return
        [
            .. texts.Where(t => t.Before != t.After)
                .Select(t => new IepChange(t.Field, IepValue.Of(t.Before), IepValue.Of(t.After), IepValue.Of(Domain))),
        ];
    }
}
