using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Iep.Contracts.Ieps;

/// <summary>A service given in regular sessions by one provider.</summary>
/// <param name="Mode"><c>Individual</c> or <c>Group</c>.</param>
/// <param name="OfferedMode">What the catalog said when it was picked: <c>Individual</c>, <c>Group</c> or <c>Both</c>.</param>
/// <param name="StartDate">Null means that of the IEP. So for <paramref name="EndDate"/>, the last day.</param>
/// <param name="TotalSessions">Null while a date is not known and nobody set it by hand.</param>
/// <param name="IsTotalByHand">A Supervisor set it. It stays when the dates or the sessions per week change.</param>
/// <param name="ExtraSessions">Those that somebody added to a calculated total, which has them in it. A total by hand grows instead.</param>
/// <param name="HasEnded">Its end date has come.</param>
public sealed record IepSessionServiceItem(
    Guid Id, IepEntry Service, IepPerson Provider, int SessionsPerWeek, int SessionMinutes, string Mode, string OfferedMode, DateOnly? StartDate,
    DateOnly? EndDate, int? TotalSessions, bool IsTotalByHand, int ExtraSessions, bool HasEnded);

/// <summary>What became of a suggestion.</summary>
/// <param name="Status"><c>Waiting</c>, <c>Approved</c> or <c>Rejected</c>.</param>
/// <param name="DecidedBy">Null while it waits, and when the system rejected it.</param>
/// <param name="Reason">Why it was rejected, when somebody wrote it.</param>
/// <param name="RejectCode">In place of the reason when the system rejected it: <c>IepEnded</c>.</param>
public sealed record IepSuggestionItem(
    Guid Id, string Status, IepPerson SuggestedBy, DateTimeOffset SuggestedAt, IepPerson? DecidedBy, DateTimeOffset? DecidedAt, string? Reason,
    string? RejectCode);

/// <summary>Help without sessions.</summary>
/// <param name="StartDate">Null means that of the IEP. So for <paramref name="EndDate"/>, the last day.</param>
/// <param name="Responsible">Someone from the staff of the branch. It gives them no access to the student.</param>
/// <param name="HasEnded">Its end date has come.</param>
/// <param name="Suggestion">Null when a Supervisor added it.</param>
public sealed record IepSupportServiceItem(
    Guid Id, IepEntry Service, string Goal, string Activities, DateOnly? StartDate, DateOnly? EndDate, IepPerson Responsible, string? OutsideCentre,
    bool HasEnded, IepSuggestionItem? Suggestion);

/// <param name="Text">Null when nothing was written.</param>
public sealed record IepMedications(string? Text);

/// <param name="StaffNote">What staff need to know, for everyone who reads the IEP.</param>
/// <param name="Medications">Names and doses. Left out of the answer for who may not read them.</param>
public sealed record IepMedicalSupport(
    string? StaffNote, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IepMedications? Medications);

/// <summary>The services of an IEP. The ended ones stay in it, after those that still run.</summary>
/// <param name="SuggestedSupportServices">Not part of the IEP: they wait for a Supervisor, or one rejected them.</param>
/// <param name="ResponsibleWithoutService">Who is responsible for objectives and gives no session service that still runs. A warning:
/// it blocks nothing. Empty on an IEP that is no longer open.</param>
/// <param name="CanSuggest">The caller suggests something for this IEP, in the status it has now.</param>
/// <param name="CanRemove">The caller takes a session service or a support service off that was added by mistake: only while the IEP is a
/// Draft. A suggested one is rejected instead.</param>
public sealed record IepServices(
    IReadOnlyList<IepSessionServiceItem> SessionServices, IReadOnlyList<IepSupportServiceItem> SupportServices,
    IReadOnlyList<IepSupportServiceItem> SuggestedSupportServices, IReadOnlyList<IepPerson> ResponsibleWithoutService, IepMedicalSupport MedicalSupport,
    bool CanSuggest, bool CanRemove);

// ---- what can be picked

/// <summary>An entry of the catalog's Services list that is offered to the student.</summary>
/// <param name="Mode"><c>Individual</c>, <c>Group</c> or <c>Both</c>.</param>
/// <param name="SessionMinutes">Null, like <paramref name="SessionsPerWeek"/>, for a service that is meant to be given without
/// sessions.</param>
/// <param name="IsLinked">Linked to a diagnosis of the student or its category.</param>
/// <param name="AgeRanges">None: it is for every age.</param>
public sealed record OfferedIepService(
    Guid Id, string Code, string NameAr, string NameEn, string Mode, int? SessionMinutes, int? SessionsPerWeek, bool IsLinked, IReadOnlyList<IepEntry> AgeRanges);

/// <summary>The linked ones come first in both lists.</summary>
/// <param name="Services">Those for the Age range of the IEP and those for every age.</param>
/// <param name="OtherAges">The rest, which can be picked too.</param>
public sealed record IepServiceOffer(IReadOnlyList<OfferedIepService> Services, IReadOnlyList<OfferedIepService> OtherAges, int OtherAgesCount);

/// <summary>For who may change the IEP or suggest something for it.</summary>
public sealed record GetIepServiceOfferQuery(Guid Id) : IQuery<IepServiceOffer>;

/// <summary>The staff of the student's branch, by name: who can be responsible for a support service. For the same callers.</summary>
public sealed record ListIepBranchStaffQuery(Guid Id, string? Search, int Page = 1, int PageSize = 20) : IQuery<PageResponse<IepPerson>>;

// ---- session services

/// <summary>What is set on a session service, when it is added and with every change.</summary>
public interface ISessionServiceValues
{
    /// <summary>The entry of the catalog.</summary>
    Guid? ServiceId { get; }

    int? SessionsPerWeek { get; }

    int? SessionMinutes { get; }

    /// <summary><c>Individual</c> or <c>Group</c>. It can be left out when the entry offers only one of them.</summary>
    string? Mode { get; }

    /// <summary>Null for that of the IEP, like <see cref="EndDate"/>.</summary>
    DateOnly? StartDate { get; }

    DateOnly? EndDate { get; }
}

/// <summary>Adds one to a Draft or Active IEP. The sessions per week and the session length come from the entry when they are left
/// out.</summary>
/// <param name="ProviderId">A care team member who works in the student's branch.</param>
public sealed record AddSessionServiceCommand(
    Guid Id, Guid? ServiceId, Guid? ProviderId, int? SessionsPerWeek, int? SessionMinutes, string? Mode, DateOnly? StartDate, DateOnly? EndDate,
    uint? ExpectedVersion) : ICommand<IepItem>, ISessionServiceValues;

/// <summary>Everything but the provider and the total, which have commands of their own. Another entry only on a Draft.</summary>
/// <param name="ConfirmedDays">The days of sessions that the Supervisor saw and lets go, one for each session. When the change removes a session with
/// another day, nothing is saved, and the refusal names every day that would go. So in each command that has it. Null for none.</param>
public sealed record ChangeSessionServiceCommand(
    Guid Id, Guid SessionServiceId, Guid? ServiceId, int? SessionsPerWeek, int? SessionMinutes, string? Mode, DateOnly? StartDate, DateOnly? EndDate,
    IReadOnlyList<DateOnly>? ConfirmedDays, uint? ExpectedVersion) : ICommand<IepItem>, ISessionServiceValues;

/// <param name="TotalSessions">Null goes back to the calculated one.</param>
public sealed record SetTotalSessionsCommand(
    Guid Id, Guid SessionServiceId, int? TotalSessions, IReadOnlyList<DateOnly>? ConfirmedDays, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="EndDate">Its last day.</param>
public sealed record EndSessionServiceCommand(
    Guid Id, Guid SessionServiceId, DateOnly? EndDate, IReadOnlyList<DateOnly>? ConfirmedDays, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Takes one off a Draft, also when it came from an earlier IEP. On an Active IEP it is ended instead.</summary>
public sealed record RemoveSessionServiceCommand(Guid Id, Guid SessionServiceId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>Somebody is responsible for this objective from now on.</summary>
public sealed record ObjectiveTakenOver(Guid ObjectiveId, Guid ResponsibleId);

/// <summary>Gives the service to somebody else. Nobody has to take over the objectives: the answer says which ones the old provider
/// still has, and the same command, sent again with <paramref name="TakenOver"/>, hands them over.</summary>
/// <param name="TakenOver">Null for none.</param>
/// <param name="ConfirmedDays">As in <see cref="ChangeSessionServiceCommand"/>. Another provider makes no fewer sessions by itself, but the service can have
/// more than its total since the start of one was undone.</param>
public sealed record ChangeServiceProviderCommand(
    Guid Id, Guid SessionServiceId, Guid? ProviderId, IReadOnlyList<ObjectiveTakenOver>? TakenOver, IReadOnlyList<DateOnly>? ConfirmedDays,
    uint? ExpectedVersion) : ICommand<ServiceProviderChange>;

public sealed record IepObjectiveName(Guid Id, IepText Performance);

/// <param name="PreviousProvider">Null when the provider stayed the same.</param>
/// <param name="ObjectivesOfPrevious">What the previous provider is still responsible for on this IEP: the page asks who takes it
/// over.</param>
public sealed record ServiceProviderChange(IepItem Iep, IepPerson? PreviousProvider, IReadOnlyList<IepObjectiveName> ObjectivesOfPrevious);

// ---- support services

/// <summary>What a support service says, when it is added or suggested and with every change.</summary>
public interface ISupportServiceValues
{
    /// <summary>The entry of the catalog.</summary>
    Guid? ServiceId { get; }

    string? Goal { get; }

    string? Activities { get; }

    /// <summary>Null for that of the IEP, like <see cref="EndDate"/>.</summary>
    DateOnly? StartDate { get; }

    DateOnly? EndDate { get; }

    /// <summary>Anyone from the staff of the student's branch.</summary>
    Guid? ResponsibleId { get; }

    string? OutsideCentre { get; }
}

public sealed record AddSupportServiceCommand(
    Guid Id, Guid? ServiceId, string? Goal, string? Activities, DateOnly? StartDate, DateOnly? EndDate, Guid? ResponsibleId, string? OutsideCentre,
    uint? ExpectedVersion) : ICommand<IepItem>, ISupportServiceValues;

/// <summary>Another entry only on a Draft.</summary>
public sealed record ChangeSupportServiceCommand(
    Guid Id, Guid SupportServiceId, Guid? ServiceId, string? Goal, string? Activities, DateOnly? StartDate, DateOnly? EndDate, Guid? ResponsibleId,
    string? OutsideCentre, uint? ExpectedVersion) : ICommand<IepItem>, ISupportServiceValues;

/// <param name="EndDate">Its last day.</param>
public sealed record EndSupportServiceCommand(Guid Id, Guid SupportServiceId, DateOnly? EndDate, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>As <see cref="RemoveSessionServiceCommand"/>. Not for one that is only suggested.</summary>
public sealed record RemoveSupportServiceCommand(Guid Id, Guid SupportServiceId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>By a care team member or a Supervisor. It is not part of the IEP until a Supervisor approves it.</summary>
public sealed record SuggestSupportServiceCommand(
    Guid Id, Guid? ServiceId, string? Goal, string? Activities, DateOnly? StartDate, DateOnly? EndDate, Guid? ResponsibleId, string? OutsideCentre,
    uint? ExpectedVersion) : ICommand<IepItem>, ISupportServiceValues;

// ---- suggestions of every kind

/// <summary>What was suggested becomes part of the IEP as it is.</summary>
public sealed record ApproveSuggestionCommand(Guid Id, Guid SuggestionId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="Reason">Optional. Every reader of the IEP sees it.</param>
public sealed record RejectSuggestionCommand(Guid Id, Guid SuggestionId, string? Reason, uint? ExpectedVersion) : ICommand<IepItem>;

// ---- medical support

/// <param name="Text">Empty for none.</param>
public sealed record ChangeStaffMedicalNoteCommand(Guid Id, string? Text, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="Text">Empty for none.</param>
public sealed record ChangeMedicationsCommand(Guid Id, string? Text, uint? ExpectedVersion) : ICommand<IepItem>;
