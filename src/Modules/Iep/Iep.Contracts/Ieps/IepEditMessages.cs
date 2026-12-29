using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

/// <summary>The settings of an IEP template, or those a Supervisor gives an IEP, with the names and values of
/// <see cref="IepSettingsItem"/>. All of them are sent, also those that stay as they are.</summary>
/// <param name="LengthMonths">Only with the length <c>Months</c>.</param>
/// <param name="SessionsWithoutImprovement">Null turns the rule off. So for the two after it.</param>
public sealed record IepSettingsValues(
    string? Length,
    int? LengthMonths,
    int? NoticeDays,
    int? GraceDays,
    string? BehaviourPlan,
    string? TransitionPlan,
    string? FamilyRole,
    string? Consultation,
    int? SessionsWithoutImprovement,
    int? DaysWithoutSession,
    int? FollowUpCheckDays,
    IepMasteryRule? MasteryRule,
    IReadOnlyList<string>? GuardianSees);

/// <param name="EndMonths">Not included.</param>
/// <param name="HoldsAge">The student's age on the IEP is in it.</param>
public sealed record OfferedAgeRange(Guid Id, string Code, string NameAr, string NameEn, int StartMonths, int EndMonths, bool HoldsAge);

/// <param name="WhenToUse">Null when the catalog has no note.</param>
/// <param name="AgeRanges">From the youngest. None: it is for every age.</param>
/// <param name="FitsAgeRange">It is for the Age range of the IEP, or for every age.</param>
public sealed record OfferedIepTemplate(
    Guid Id, string Code, string NameAr, string NameEn, bool IsStandard, IepText? WhenToUse, IReadOnlyList<IepEntry> AgeRanges, bool FitsAgeRange,
    IepSettingsValues Settings);

/// <summary>What a Supervisor chooses from when they set up an IEP.</summary>
/// <param name="AgeRanges">The active ones, from the youngest.</param>
/// <param name="Templates">The active ones: the standard template first, then by code. The one the IEP has can be missing, when it
/// is no longer active.</param>
/// <param name="AgeRangeTemplateId">The template that a new IEP of the same Age range starts on.</param>
public sealed record IepSetUpOptions(IReadOnlyList<OfferedAgeRange> AgeRanges, IReadOnlyList<OfferedIepTemplate> Templates, Guid AgeRangeTemplateId);

/// <param name="OtherTemplate">The template of the new Age range, when it is not the one the IEP has and the IEP is a Draft: the page
/// asks whether to switch to it. Null when there is nothing to ask.</param>
public sealed record AgeRangeChosen(IepItem Iep, IepEntry? OtherTemplate);

/// <summary>For who may change the IEP.</summary>
public sealed record GetIepSetUpOptionsQuery(Guid Id) : IQuery<IepSetUpOptions>;

/// <summary>Gives a Draft or Active IEP another Age range, or one when it has none. It never switches the template.</summary>
public sealed record ChooseIepAgeRangeCommand(Guid Id, Guid? AgeRangeId, uint? ExpectedVersion) : ICommand<AgeRangeChosen>;

/// <summary>Gives a Draft IEP another template. The settings changed by hand stay, and the others come from the new one.</summary>
public sealed record SwitchIepTemplateCommand(Guid Id, Guid? TemplateId, uint? ExpectedVersion) : ICommand<IepItem>;

/// <summary>The start button of the first screen of a Draft IEP. A second time it changes nothing.</summary>
public sealed record StartIepCommand(Guid Id, uint? ExpectedVersion) : ICommand<IepItem>;

public sealed record ChangeIepSettingsCommand(Guid Id, IepSettingsValues? Settings, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="PresentLevelId">The one of a domain.</param>
public sealed record ChangePresentLevelCommand(Guid Id, Guid PresentLevelId, IepText? Strengths, IepText? Needs, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="Text">Empty for none.</param>
public sealed record ChangeFamilyPrioritiesCommand(Guid Id, string? Text, uint? ExpectedVersion) : ICommand<IepItem>;

/// <param name="Text">Empty for none.</param>
public sealed record ChangeStudentViewsCommand(Guid Id, string? Text, uint? ExpectedVersion) : ICommand<IepItem>;
