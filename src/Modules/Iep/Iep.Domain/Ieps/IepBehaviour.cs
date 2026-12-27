using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>What the student likely gets from a behaviour. Stored by name.</summary>
internal enum LikelyReason
{
    Attention,
    ItemOrActivity,

    /// <summary>To avoid or stop something.</summary>
    Avoidance,
    Sensory,
}

/// <summary>What an entry of the behaviour plan says.</summary>
/// <param name="Strategies">Teaching strategies of the catalog, at least one.</param>
/// <param name="Objective">A Quantity objective of the same IEP that measures the behaviour; null for none.</param>
internal sealed record BehaviourTerms(
    string Behaviour, LikelyReason Reason, IReadOnlyList<PickedEntry> Strategies, Guid ResponsibleId, string Replacement, string WhatToDo, IepObjective? Objective);

/// <summary>One target behaviour in the behaviour plan of an IEP.</summary>
internal sealed class IepBehaviour : IAuditable
{
    public const int TextMaxLength = 500;

    private readonly List<IepBehaviourStrategy> strategies = [];

    private IepBehaviour()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }

    [AuditIgnore]
    public string Behaviour { get; private set; } = string.Empty;

    [AuditIgnore]
    public LikelyReason Reason { get; private set; }

    /// <summary>On the care team when they were chosen.</summary>
    public Guid ResponsibleId { get; private set; }

    [AuditIgnore]
    public string Replacement { get; private set; } = string.Empty;

    /// <summary>When the behaviour happens.</summary>
    [AuditIgnore]
    public string WhatToDo { get; private set; } = string.Empty;

    /// <summary>Its measurement type stays Quantity while it is named here. The link stays when it is stopped, and goes with it when it is
    /// removed.</summary>
    public Guid? ObjectiveId { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }

    public IReadOnlyList<IepBehaviourStrategy> Strategies => strategies;

    public static IepBehaviour Of(Guid iepId, BehaviourTerms terms, DateTimeOffset now)
    {
        IepBehaviour added = new() { Id = Guid.CreateVersion7(), IepId = iepId, AddedAt = now };
        added.Take(terms);
        return added;
    }

    /// <param name="responsible">Who is responsible, as the history shows them.</param>
    /// <param name="objective">The linked one.</param>
    public ServiceValue[] Values(IepValue responsible, IepObjective? objective) =>
    [
        ServiceValue.Of("behaviour", Behaviour),
        ServiceValue.Of("likelyReason", Reason.ToString()),
        new("strategies", IepValue.NamesOf(strategies.Select(s => s.Strategy).OrderBy(s => s.Code, StringComparer.Ordinal))),
        new("responsible", responsible),
        ServiceValue.Of("replacementBehaviour", Replacement),
        ServiceValue.Of("whatToDo", WhatToDo),
        new("linkedObjective", objective is null ? null : IepValue.Of(objective.Performance)),
    ];

    /// <summary>The one name of the entry: an IEP can have several.</summary>
    public IepValue Name => IepValue.Of(Behaviour)!;

    public void Take(BehaviourTerms terms)
    {
        (Behaviour, Reason, ResponsibleId) = (terms.Behaviour, terms.Reason, terms.ResponsibleId);
        (Replacement, WhatToDo, ObjectiveId) = (terms.Replacement, terms.WhatToDo, terms.Objective?.Id);
        strategies.RemoveAll(s => terms.Strategies.All(t => t.Id != s.StrategyId));
        strategies.AddRange(terms.Strategies.Where(t => strategies.All(s => s.StrategyId != t.Id)).Select(t => IepBehaviourStrategy.Of(this, t)).ToArray());
    }

    public void Unlink() => ObjectiveId = null;
}

/// <summary>A teaching strategy of the catalog that an entry of the behaviour plan uses, with the names it had when it was picked.</summary>
internal sealed class IepBehaviourStrategy : IAuditable
{
    private IepBehaviourStrategy()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid IepBehaviourId { get; private set; }
    public Guid StrategyId { get; private set; }
    public string StrategyCode { get; private set; } = string.Empty;
    public string StrategyNameAr { get; private set; } = string.Empty;
    public string StrategyNameEn { get; private set; } = string.Empty;

    public PickedEntry Strategy => new(StrategyId, StrategyCode, StrategyNameAr, StrategyNameEn);

    public static IepBehaviourStrategy Of(IepBehaviour behaviour, PickedEntry strategy) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = behaviour.IepId,
        IepBehaviourId = behaviour.Id,
        StrategyId = strategy.Id,
        StrategyCode = strategy.Code,
        StrategyNameAr = strategy.NameAr,
        StrategyNameEn = strategy.NameEn,
    };
}
