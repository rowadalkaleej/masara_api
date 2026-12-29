using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Iep.Contracts.Ieps;

// What a guardian reads of the IEPs of their child. Every value is put here by hand: nothing that is added to the answer for the staff
// comes along.

/// <summary>A term of the page.</summary>
/// <param name="IsCurrent">The page opens on it: the last one that has begun, also between two terms and after the last one.</param>
public sealed record GuardianIepTerm(Guid Id, string NameAr, string NameEn, DateOnly StartDate, DateOnly EndDate, bool IsCurrent);

/// <param name="Status"><c>NotStarted</c>, <c>InProgress</c>, <c>Mastered</c> or <c>Stopped</c>. What only the staff knows, such as a rule
/// that was met and waits to be confirmed, is <c>InProgress</c>.</param>
/// <param name="MeasurementType">As on <see cref="IepObjectiveItem"/>. The baseline and the target are in it.</param>
/// <param name="Unit">Only of a quantity, like the direction.</param>
public sealed record GuardianObjective(
    IepText Performance, IepText Condition, IepText Criterion, string Status, string MeasurementType, IepText? Unit, string? Direction, decimal? Baseline,
    DateOnly? BaselineOn, decimal? Target);

/// <param name="Subject">Only of a goal of the Academic domain that has one.</param>
public sealed record GuardianGoal(IepText Domain, IepText? Subject, IReadOnlyList<GuardianObjective> Objectives);

/// <summary>Who gives a service.</summary>
public sealed record GuardianProvider(string FullName, string? FullNameEn);

/// <param name="Mode"><c>Individual</c> or <c>Group</c>.</param>
/// <param name="StartDate">That of the IEP when the service has none of its own. So for <paramref name="EndDate"/>, the last day.</param>
public sealed record GuardianService(
    IepText Service, GuardianProvider Provider, int SessionsPerWeek, int SessionMinutes, string Mode, DateOnly StartDate, DateOnly EndDate);

/// <param name="StartDate">As on <see cref="GuardianService"/>, like <paramref name="EndDate"/>.</param>
public sealed record GuardianSupportService(
    IepText Service, string Goal, string Activities, DateOnly StartDate, DateOnly EndDate, string? OutsideCentre);

/// <param name="Type">As on <see cref="IepAccommodationItem"/>.</param>
/// <param name="Subjects">None when it is for all subjects.</param>
public sealed record GuardianAccommodation(IepText Accommodation, string Type, bool ForAllSubjects, IReadOnlyList<IepText> Subjects, string? Note);

/// <param name="Kind">As on <see cref="IepPlacementItem"/>.</param>
public sealed record GuardianPlacement(string Kind, int? PeriodsPerWeek, string? SharedActivities);

public sealed record GuardianTransitionAction(string Description, DateOnly DueDate, bool IsDone);

/// <param name="Type">As on <see cref="IepTransitionPlan"/>.</param>
public sealed record GuardianTransitionPlan(string Type, DateOnly ExpectedDate, IReadOnlyList<GuardianTransitionAction> Actions);

/// <param name="Objective">What the child practises at home.</param>
public sealed record GuardianPractice(IepText Objective, IepText Instruction);

public sealed record GuardianFamilyRole(IReadOnlyList<GuardianPractice> Practices, string? ContactHow, string? ContactHowOften, string? Guidance);

/// <param name="LikelyReason">As on <see cref="IepBehaviourItem"/>.</param>
public sealed record GuardianBehaviour(
    string Behaviour, string LikelyReason, IReadOnlyList<IepText> Strategies, string ReplacementBehaviour, string WhatToDo);

/// <param name="NeedToKnow">What the staff need to know about the child.</param>
/// <param name="Medications">Names and doses.</param>
public sealed record GuardianMedicalInformation(string? NeedToKnow, string? Medications);

/// <summary>What the child can do now in one domain, and what they need. Only what was written: not by whom.</summary>
/// <param name="Strengths">Null for none, like <paramref name="Needs"/>. One of the two is there.</param>
public sealed record GuardianPresentLevel(IepText Domain, IepText? Strengths, IepText? Needs);

/// <summary>How far the child is with one objective.</summary>
/// <param name="Status">As on <see cref="GuardianObjective"/>, like the two after it.</param>
/// <param name="Percent">As on <see cref="IepObjectiveProgress"/>.</param>
/// <param name="Latest">The latest result; null without one.</param>
public sealed record GuardianObjectiveProgress(
    IepText Performance, string Status, string MeasurementType, IepText? Unit, decimal? Percent, IepLatestResult? Latest);

/// <param name="Percent">As on <see cref="IepProgressAverage"/>, like the two after it.</param>
/// <param name="IsMastered">As on <see cref="IepGoalItem"/>.</param>
public sealed record GuardianGoalProgress(
    IepText Domain, IepText? Subject, decimal? Percent, int Mastered, int Of, bool IsMastered, IReadOnlyList<GuardianObjectiveProgress> Objectives);

/// <summary>The progress of the child. It has the wording of the objectives, also when the goals are not shown.</summary>
/// <param name="Percent">Over all objectives of the IEP, as on <see cref="IepProgressAverage"/>, like the two after it.</param>
public sealed record GuardianProgress(decimal? Percent, int Mastered, int Of, IReadOnlyList<GuardianGoalProgress> Goals);

/// <summary>One IEP of the child, with the parts that a Supervisor confirmed for the guardians. A part that they did not confirm is not in the
/// answer, and neither is an optional one with nothing written in it.</summary>
/// <param name="Status"><c>Active</c>, <c>Completed</c> or <c>Cancelled</c>.</param>
/// <param name="EndedOn">Null while it is Active.</param>
public sealed record GuardianIep(Guid Id, string Status, DateOnly StartDate, DateOnly EndDate, DateOnly? EndedOn)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GuardianGoal>? GoalsAndObjectives { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GuardianService>? Services { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GuardianAccommodation>? Accommodations { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianProgress? Progress { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianPlacement? Placement { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GuardianSupportService>? SupportServices { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianTransitionPlan? TransitionPlan { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianFamilyRole? FamilyRole { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GuardianBehaviour>? BehaviourPlan { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianMedicalInformation? MedicalInformation { get; init; }

    /// <summary>By domain.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GuardianPresentLevel>? PresentLevel { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FamilyPriorities { get; init; }

    /// <summary>The student's own.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StudentViews { get; init; }
}

/// <param name="Terms">The current one, and the earlier ones in which an IEP that the guardian sees was in force. The newest first. None while
/// no term has begun.</param>
/// <param name="TermId">The term that <paramref name="Ieps"/> are of; null without terms.</param>
/// <param name="Ieps">Those that were in force in the term, the newest first. It is empty in the same way when there is none, when a Draft is
/// being prepared, and when nothing is shown.</param>
public sealed record GuardianIepPage(IepStudent Student, IReadOnlyList<GuardianIepTerm> Terms, Guid? TermId, IReadOnlyList<GuardianIep> Ieps);

/// <summary>For a guardian of the student. There is no command for them.</summary>
/// <param name="TermId">Null for the current term.</param>
public sealed record GetGuardianIepQuery(Guid StudentId, Guid? TermId) : IQuery<GuardianIepPage>;

/// <summary>What the child did for one objective. The fields of its measurement type are those of <see cref="IepSessionResult"/>. A note that the staff
/// wrote beside it is not here.</summary>
public sealed record GuardianSessionResult(
    IepText Objective, string MeasurementType, IepText? Unit, int? Score, decimal? Quantity, int? Correct, int? Attempts, decimal? Percentage, string? HelpGiven);

/// <summary>A file of a session that a Supervisor shows the guardians. Who added it and when is not here.</summary>
/// <param name="Kind">As on <see cref="IepSessionFile"/>.</param>
public sealed record GuardianSessionFile(Guid Id, string Kind, string FileName, string ContentType, long SizeBytes);

/// <summary>A session of the child that a Supervisor lets the guardians read. Nothing of it says that there are others, or that it was changed.</summary>
/// <param name="Status"><c>Complete</c> or <c>NotHeld</c>.</param>
/// <param name="HeldDate">Only of a Complete one, like the next four and the files.</param>
/// <param name="HeldBy">Who held it, which can be a substitute.</param>
/// <param name="PlannedDate">Only of one that was Not held; null when it had no day.</param>
/// <param name="NotHeldReason">Only of one that was Not held: <c>StudentAbsent</c>, <c>StaffAbsent</c>, <c>SchoolClosed</c> or <c>Other</c>.</param>
/// <param name="Files">Those that they are shown, the oldest first. Nothing says that there are others.</param>
public sealed record GuardianSession(
    IepText Service, string Status, DateOnly? HeldDate, GuardianProvider? HeldBy, int? ActualMinutes, IReadOnlyList<GuardianSessionResult>? Results,
    string? SessionNote, DateOnly? PlannedDate, string? NotHeldReason, IReadOnlyList<GuardianSessionFile>? Files);

/// <summary>The sessions of one IEP on the page of <see cref="GetGuardianIepQuery"/>, for the same people, the newest first. It is empty in the same way when
/// there is none and when a Supervisor does not show them.</summary>
/// <param name="TermId">As there. The sessions of these days are in it.</param>
public sealed record ListGuardianSessionsQuery(Guid StudentId, Guid IepId, Guid? TermId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<GuardianSession>>;

/// <summary>Shows a Cancelled IEP to the guardians with the parts that were confirmed for it, or hides it again.</summary>
public sealed record ShowCancelledIepCommand(Guid Id, bool? IsShown, uint? ExpectedVersion) : ICommand<IepItem>;
