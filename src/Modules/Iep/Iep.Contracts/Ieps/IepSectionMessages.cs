using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

/// <summary>Whether an optional section is on the IEP.</summary>
/// <param name="State">What the settings say: <c>Hidden</c>, <c>Shown</c> or <c>Required</c>.</param>
/// <param name="IsShown">The settings show it, a Supervisor added it, or somebody wrote in it. Without it the section has nothing in
/// it.</param>
/// <param name="IsAdded">A Supervisor added it by hand.</param>
/// <param name="HasEntry">It has at least one entry, which a required section needs before activation: a target behaviour, the transition
/// plan, an objective to practise at home, or a consultation.</param>
/// <param name="CanAdd">The caller adds it: it is hidden.</param>
/// <param name="CanRemove">The caller hides it again: it was added by hand and nobody wrote in it.</param>
public sealed record IepSectionState(string State, bool IsShown, bool IsAdded, bool HasEntry, bool CanAdd, bool CanRemove);

/// <summary>An objective of the IEP that a section names.</summary>
/// <param name="Status">As on the objective: null while the IEP is a Draft, and of a Pending objective.</param>
public sealed record IepNamedObjective(Guid Id, IepText Performance, string? Status, bool IsPending);

/// <param name="LikelyReason"><c>Attention</c>, <c>ItemOrActivity</c>, <c>Avoidance</c> or <c>Sensory</c>.</param>
/// <param name="Strategies">Teaching strategies of the catalog, by code.</param>
/// <param name="WhatToDo">When the behaviour happens.</param>
/// <param name="Objective">The Quantity objective that measures it; null for none.</param>
public sealed record IepBehaviourItem(
    Guid Id, string Behaviour, string LikelyReason, IReadOnlyList<IepEntry> Strategies, IepPerson Responsible, string ReplacementBehaviour, string WhatToDo,
    IepNamedObjective? Objective);

/// <param name="Entries">One for each target behaviour, the first added first.</param>
public sealed record IepBehaviourPlan(IepSectionState Section, IReadOnlyList<IepBehaviourItem> Entries);

/// <param name="DoneAt">Null while it is not done, like <paramref name="DoneBy"/>.</param>
public sealed record IepTransitionActionItem(
    Guid Id, string Description, IepPerson Responsible, DateOnly DueDate, bool IsDone, DateTimeOffset? DoneAt, IepPerson? DoneBy);

/// <param name="Type"><c>NextStage</c>, <c>Inclusion</c>, <c>VocationalTraining</c> or <c>Work</c>; null while there is no plan, like
/// <paramref name="ExpectedDate"/>.</param>
/// <param name="Actions">By due date.</param>
public sealed record IepTransitionPlan(IepSectionState Section, string? Type, DateOnly? ExpectedDate, IReadOnlyList<IepTransitionActionItem> Actions);

/// <param name="IsPrefilled">The instruction is still the family activity that the catalog suggests.</param>
public sealed record IepFamilyPracticeItem(Guid Id, IepNamedObjective Objective, IepText Instruction, bool IsPrefilled);

/// <param name="Practices">The objectives to practise at home, each once.</param>
/// <param name="ContactHow">How the school contacts the family; null for none, like the two after it.</param>
/// <param name="Guidance">What the family was told.</param>
/// <param name="DoneMarks">What the guardians marked done, the last one first. Only for the Supervisors and the care team members; for every other
/// reader it is left out. It counts in no progress.</param>
public sealed record IepFamilyRole(
    IepSectionState Section, IReadOnlyList<IepFamilyPracticeItem> Practices, string? ContactHow, string? ContactHowOften, string? Guidance,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IepDoneMark>? DoneMarks);

/// <summary>An activity that a guardian did at home and marked done.</summary>
/// <param name="Objective">In the words that were sent to the guardians, like <paramref name="Instruction"/>.</param>
/// <param name="By">Null for a guardian whose account was erased since.</param>
/// <param name="PhotoName">Null without a photo.</param>
public sealed record IepDoneMark(
    Guid Id, Guid ObjectiveId, IepText Objective, IepText Instruction, IepPerson? By, DateTimeOffset At, string? Note, string? PhotoName);

/// <summary>Opens the photo of a done mark, for whoever is given <see cref="IepFamilyRole.DoneMarks"/>; 404 for everyone else.</summary>
public sealed record OpenDoneMarkPhotoQuery(Guid Id, Guid DoneMarkId) : IQuery<IepFileContent>;

/// <param name="Participants">Who took part, as somebody wrote it.</param>
/// <param name="CorrectedBy">Null while nobody corrected it, like <paramref name="CorrectedAt"/>.</param>
/// <param name="CanEdit">The caller corrects it: a Supervisor, or who added it while they are on the care team. Only a Supervisor removes
/// it.</param>
public sealed record IepConsultationItem(
    Guid Id, DateOnly HeldOn, string Participants, string Topic, string? Outcome, string? Notes, IepPerson AddedBy, DateTimeOffset AddedAt, IepPerson? CorrectedBy,
    DateTimeOffset? CorrectedAt, bool CanEdit);

/// <param name="Entries">The last held first.</param>
/// <param name="CanAddEntry">The caller logs one on this IEP, in the status it has now.</param>
public sealed record IepConsultationLog(IepSectionState Section, IReadOnlyList<IepConsultationItem> Entries, bool CanAddEntry);

/// <summary>The optional sections. Who edits the IEP edits them; the consultation has a right of its own.</summary>
public sealed record IepOptionalSections(
    IepBehaviourPlan BehaviourPlan, IepTransitionPlan TransitionPlan, IepFamilyRole FamilyRole, IepConsultationLog Consultation);

// ---- whether a section is on the IEP

/// <summary>Adds a hidden section. One that is on the IEP already stays as it is.</summary>
/// <param name="Section"><c>BehaviourPlan</c>, <c>TransitionPlan</c>, <c>FamilyRole</c> or <c>Consultation</c>.</param>
public sealed record AddIepSectionCommand(Guid Id, string? Section, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Hides a section again that was added by hand, while nobody wrote in it.</summary>
public sealed record RemoveIepSectionCommand(Guid Id, string? Section, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- behaviour plan

/// <summary>What an entry says, when it is added and with every change.</summary>
public interface IBehaviourValues
{
    string? Behaviour { get; }

    string? LikelyReason { get; }

    IReadOnlyList<Guid>? StrategyIds { get; }

    /// <summary>A care team member who works in the student's branch.</summary>
    Guid? ResponsibleId { get; }

    string? ReplacementBehaviour { get; }

    string? WhatToDo { get; }

    /// <summary>A Quantity objective of this IEP; null for none.</summary>
    Guid? ObjectiveId { get; }
}

public sealed record AddIepBehaviourCommand(
    Guid Id, string? Behaviour, string? LikelyReason, IReadOnlyList<Guid>? StrategyIds, Guid? ResponsibleId, string? ReplacementBehaviour, string? WhatToDo,
    Guid? ObjectiveId, uint? ExpectedVersion) : ICommand<IepItem>, IBehaviourValues;

public sealed record ChangeIepBehaviourCommand(
    Guid Id, Guid BehaviourId, string? Behaviour, string? LikelyReason, IReadOnlyList<Guid>? StrategyIds, Guid? ResponsibleId, string? ReplacementBehaviour,
    string? WhatToDo, Guid? ObjectiveId, uint? ExpectedVersion) : ICommand<IepItem>, IBehaviourValues;

public sealed record RemoveIepBehaviourCommand(Guid Id, Guid BehaviourId, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- transition plan

/// <summary>Starts the one transition plan of the IEP, or changes it.</summary>
public sealed record ChangeTransitionPlanCommand(Guid Id, string? Type, DateOnly? ExpectedDate, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>With its actions.</summary>
public sealed record RemoveTransitionPlanCommand(Guid Id, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>What an action says, when it is added and with every change.</summary>
public interface ITransitionActionValues
{
    string? Description { get; }

    /// <summary>Anyone from the staff of the student's branch.</summary>
    Guid? ResponsibleId { get; }

    DateOnly? DueDate { get; }
}

public sealed record AddTransitionActionCommand(Guid Id, string? Description, Guid? ResponsibleId, DateOnly? DueDate, uint? ExpectedVersion)
    : ICommand<IepItem>, ITransitionActionValues;

public sealed record ChangeTransitionActionCommand(
    Guid Id, Guid ActionId, string? Description, Guid? ResponsibleId, DateOnly? DueDate, uint? ExpectedVersion) : ICommand<IepItem>, ITransitionActionValues;

/// <summary>Ticks the action as done, or takes the tick back.</summary>
public sealed record TickTransitionActionCommand(Guid Id, Guid ActionId, bool? IsDone, uint? ExpectedVersion) : ICommand<IepItem>;

public sealed record RemoveTransitionActionCommand(Guid Id, Guid ActionId, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- family role

/// <summary>How the school contacts the family, how often, and the guidance given to them. An empty text takes it away.</summary>
public sealed record ChangeFamilyRoleCommand(Guid Id, string? ContactHow, string? ContactHowOften, string? Guidance, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="ObjectiveId">An objective of this IEP that is not Pending, Stopped or Mastered. The family practises it once.</param>
/// <param name="Instruction">In at least one language.</param>
public sealed record AddFamilyPracticeCommand(Guid Id, Guid? ObjectiveId, IepText? Instruction, uint? ExpectedVersion) : ICommand<IepItem>;

public sealed record ChangeFamilyPracticeCommand(Guid Id, Guid PracticeId, IepText? Instruction, uint? ExpectedVersion) : ICommand<IepItem>;

public sealed record RemoveFamilyPracticeCommand(Guid Id, Guid PracticeId, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- consultation

/// <summary>What an entry says, when it is added and with every correction.</summary>
public interface IConsultationValues
{
    /// <summary>Not after today, in the branch of the student.</summary>
    DateOnly? HeldOn { get; }

    string? Participants { get; }

    string? Topic { get; }

    /// <summary>Optional, like <see cref="Notes"/>.</summary>
    string? Outcome { get; }

    string? Notes { get; }
}

/// <summary>By a care team member or a Supervisor, on an Active IEP only.</summary>
public sealed record AddConsultationCommand(
    Guid Id, DateOnly? HeldOn, string? Participants, string? Topic, string? Outcome, string? Notes, uint? ExpectedVersion) : ICommand<IepItem>, IConsultationValues;

/// <summary>By a Supervisor, or by who added it while they are on the care team. The entry keeps the name of who added it.</summary>
public sealed record CorrectConsultationCommand(
    Guid Id, Guid ConsultationId, DateOnly? HeldOn, string? Participants, string? Topic, string? Outcome, string? Notes, uint? ExpectedVersion)
    : ICommand<IepItem>, IConsultationValues;

/// <summary>By a Supervisor. The history keeps what it said.</summary>
public sealed record RemoveConsultationCommand(Guid Id, Guid ConsultationId, uint? ExpectedVersion) : ICommand<IepItem>;
