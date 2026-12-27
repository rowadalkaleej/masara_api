using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

// ---- the next IEP

/// <summary>The IEP that another one was prepared from: its placement, services and accommodations came from there.</summary>
/// <param name="Status">As it is now.</param>
public sealed record IepPreparedFrom(Guid Id, string Status, DateOnly? StartDate, DateOnly? EndDate);

/// <summary>Something that came from the earlier IEP, or did not, and that a Supervisor has to look at.</summary>
/// <param name="Kind">What the catalog no longer offers did not come along: <c>LeftOutSessionService</c>, <c>LeftOutSupportService</c>,
/// <c>LeftOutAccommodation</c> or <c>LeftOutSessionForm</c>. What came along and needs somebody else: <c>SessionServiceProvider</c>,
/// <c>SupportServiceResponsible</c>, <c>BehaviourResponsible</c> or <c>TransitionActionResponsible</c>. A service whose own end date
/// comes before this IEP is expected to start: <c>SessionServiceEnds</c> or <c>SupportServiceEnds</c>. <c>AgeRange</c>: the student is no longer of
/// that age.</param>
/// <param name="Id">Of the part on this IEP; null for what was left out, and for the Age range.</param>
/// <param name="Name">In both languages when it comes from the catalog; the same text in both when somebody wrote it.</param>
public sealed record IepToSettle(string Kind, Guid? Id, IepText Name);

/// <summary>What a Supervisor still has to do on a Draft because it came from an earlier IEP.</summary>
/// <param name="ToSettle">As things are now: what is settled is no longer in it, but for what was left out.</param>
/// <param name="OffersObjectives">The objectives of the earlier IEP can be taken over (<see cref="GetIepCarryOverQuery"/>). False after a
/// re-diagnosis, whose weak points give the objectives.</param>
/// <param name="ObjectivesChosenAt">When a Supervisor first chose among them, also when they chose none. Null: nobody was asked yet.</param>
public sealed record IepCarriedOver(IReadOnlyList<IepToSettle> ToSettle, bool OffersObjectives, DateTimeOffset? ObjectivesChosenAt);

/// <summary>Makes the next Draft IEP from an Active one, without a re-diagnosis. The Active one does not change.</summary>
public sealed record PrepareNextIepCommand(Guid Id, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>An objective of the earlier IEP that can go on. A Mastered one is never offered, nor is a Pending one.</summary>
/// <param name="Id">On the earlier IEP.</param>
/// <param name="Status"><c>NotStarted</c>, <c>InProgress</c>, <c>RuleMet</c> or <c>Stopped</c>.</param>
/// <param name="Stop">Only of a stopped one.</param>
/// <param name="IsTicked">Whether it is selected before anybody chooses: not a stopped one, nor one that is on this IEP already.</param>
/// <param name="Baseline">What it starts from on this IEP: the latest result of a session that counts, else the baseline that it has.</param>
/// <param name="Responsible">Who takes it along; null when who had it has no access any more.</param>
/// <param name="Points">The names of the points that it covers.</param>
/// <param name="ObjectiveId">The objective of this IEP that it is already; null while it can be taken over.</param>
public sealed record IepObjectiveToCarry(
    Guid Id,
    IepText Performance,
    IepText Condition,
    IepText Criterion,
    IepEntry Domain,
    IepEntry? Subject,
    string Status,
    IepObjectiveStop? Stop,
    bool IsTicked,
    string MeasurementType,
    IepText? Unit,
    string? Direction,
    decimal? Target,
    decimal? Baseline,
    DateOnly? BaselineOn,
    IepPerson? Responsible,
    IReadOnlyList<IepText> Points,
    Guid? ObjectiveId);

/// <param name="ObjectivesChosenAt">As on <see cref="IepCarriedOver"/>.</param>
/// <param name="Objectives">Those that are worked on first, by priority, and then the stopped ones.</param>
public sealed record IepCarryOver(IepPreparedFrom PreparedFrom, DateTimeOffset? ObjectivesChosenAt, IReadOnlyList<IepObjectiveToCarry> Objectives);

/// <summary>For who may change the Draft, while it is one.</summary>
public sealed record GetIepCarryOverQuery(Guid Id) : IQuery<IepCarryOver>;

/// <summary>Takes these objectives of the earlier IEP over, all of them or none. An empty list says that none goes on. More can be taken later, as
/// long as it is a Draft.</summary>
/// <param name="ObjectiveIds">On the earlier IEP.</param>
public sealed record CarryObjectivesOverCommand(Guid Id, IReadOnlyList<Guid>? ObjectiveIds, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- reopening and deleting

/// <summary>Makes a Completed or a Cancelled IEP Active again, when it was Active before and no other one is.</summary>
/// <param name="EndDate">Not before today.</param>
/// <param name="ConfirmedDays">As in <see cref="ChangeSessionServiceCommand"/>: with an earlier end date there can be fewer sessions.</param>
public sealed record ReopenIepCommand(Guid Id, string? Reason, DateOnly? EndDate, IReadOnlyList<DateOnly>? ConfirmedDays, uint? ExpectedVersion)
    : ICommand<IepItem>;

/// <summary>Deletes a Draft IEP that has no session, attachment or review. The audit log keeps who did it, when and why.</summary>
public sealed record DeleteDraftIepCommand(Guid Id, string? Reason, uint? ExpectedVersion) : ICommand;

/// <summary>Whether a new Draft can be made from the last approved diagnosis, as <see cref="IepSummary.CanMakeNewDraft"/> says it. For a student
/// whose only IEP was deleted, because then no IEP says it.</summary>
public sealed record IepNewDraft(bool CanMake);

public sealed record GetIepNewDraftQuery(Guid StudentId) : IQuery<IepNewDraft>;
