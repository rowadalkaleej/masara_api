using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>What the student moves to. Stored by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum TransitionType
{
    NextStage,
    Inclusion,
    VocationalTraining,
    Work,
}

/// <summary>The transition plan of an IEP, which has one at most. Its goals are goals of the IEP like the others.</summary>
internal sealed class IepTransition : IAuditable
{
    private readonly List<IepTransitionAction> actions = [];

    private IepTransition()
    {
    }

    public Guid IepId { get; private set; }
    public TransitionType Type { get; private set; }
    public DateOnly ExpectedOn { get; private set; }

    public IReadOnlyList<IepTransitionAction> Actions => actions;

    public static IepTransition Of(Guid iepId) => new() { IepId = iepId };

    public void Take(TransitionType type, DateOnly expectedOn) => (Type, ExpectedOn) = (type, expectedOn);

    /// <param name="transition">Null while there is none.</param>
    public static ServiceValue[] ValuesOf(IepTransition? transition) =>
        [ServiceValue.Of("transitionType", transition?.Type.ToString()), ServiceValue.Of("expectedDate", transition?.ExpectedOn)];

    public void Add(IepTransitionAction action) => actions.Add(action);

    public void Remove(IepTransitionAction action) => actions.Remove(action);
}

/// <summary>What an action says.</summary>
/// <param name="ResponsibleId">Someone from the staff of the branch.</param>
internal sealed record TransitionActionTerms(string Description, Guid ResponsibleId, DateOnly DueOn);

/// <summary>Something to do before the student moves on. Naming someone in it gives them no access.</summary>
internal sealed class IepTransitionAction : IAuditable
{
    public const int DescriptionMaxLength = 500;

    private IepTransitionAction()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }

    [AuditIgnore]
    public string Description { get; private set; } = string.Empty;
    public Guid ResponsibleId { get; private set; }
    public DateOnly DueOn { get; private set; }

    /// <summary>When it was ticked as done; null while it is not.</summary>
    public DateTimeOffset? DoneAt { get; private set; }
    public Guid? DoneBy { get; private set; }

    /// <summary>The one name of the action: a plan can have several.</summary>
    public IepValue Name => IepValue.Of(Description)!;

    public static IepTransitionAction Of(Guid iepId, TransitionActionTerms terms)
    {
        IepTransitionAction action = new() { Id = Guid.CreateVersion7(), IepId = iepId };
        action.Take(terms);
        return action;
    }

    /// <param name="responsible">Who is responsible, as the history shows them.</param>
    public ServiceValue[] Values(IepValue responsible) =>
        [ServiceValue.Of("action", Description), new("responsible", responsible), ServiceValue.Of("dueDate", DueOn)];

    public void Take(TransitionActionTerms terms) => (Description, ResponsibleId, DueOn) = (terms.Description, terms.ResponsibleId, terms.DueOn);

    /// <returns>What changed: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> Tick(bool isDone, Guid by, DateTimeOffset now)
    {
        if (isDone == DoneAt is not null)
        {
            return [];
        }

        (DoneAt, DoneBy) = (isDone ? now : null, isDone ? by : null);
        return [new IepChange("done", IepValue.Of(isDone ? "false" : "true"), IepValue.Of(isDone ? "true" : "false"), Name)];
    }
}
