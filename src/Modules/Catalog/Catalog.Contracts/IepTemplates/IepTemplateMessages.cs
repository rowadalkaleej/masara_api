using BuildingBlocks.Messaging;
using Catalog.Contracts.AgeRanges;
using Catalog.Contracts.Objectives;

namespace Catalog.Contracts.IepTemplates;

/// <summary>The active IEP templates, for a Supervisor who sets up an IEP: the standard template first, then by code.</summary>
public sealed record ListOfferedIepTemplatesQuery : IQuery<IReadOnlyList<IepTemplate>>;

/// <summary>The Age range that holds a student's age and the IEP template a new IEP starts on. An inactive range holds no
/// age.</summary>
/// <param name="AgeMonths">In whole months, 0 or more. Working it out from the birth date is up to the caller.</param>
public sealed record GetStartingIepTemplateQuery(int AgeMonths) : IQuery<StartingIepTemplate>;

/// <param name="AgeRange">Null when the age is in no range.</param>
/// <param name="Template">The default template of the range, else the standard template.</param>
public sealed record StartingIepTemplate(LinkedAgeRange? AgeRange, IepTemplate Template);

/// <param name="IsStandard">The template every IEP falls back on.</param>
/// <param name="AgeRanges">From the youngest. None: the template suits every age.</param>
/// <param name="DefaultOf">The Age ranges among them that this template is the default of.</param>
public sealed record IepTemplate(
    Guid Id, string Code, string NameAr, string NameEn, bool IsStandard, bool IsReviewed, IepTemplateSettings Settings,
    IReadOnlyList<LinkedAgeRange> AgeRanges, IReadOnlyList<Guid> DefaultOf);

/// <summary>What an IEP copies when it starts, so that a later edit of the template does not change it. The same names as the
/// attributes of the template's form.</summary>
/// <param name="Length">One of <see cref="CatalogDefinitions.IepLengths"/>.</param>
/// <param name="LengthMonths">Set when the length is a number of months, null otherwise.</param>
/// <param name="NoticeDays">The notice period, in days before the end date.</param>
/// <param name="GraceDays">The grace period, in days after the end date.</param>
/// <param name="BehaviourPlan">One of <see cref="CatalogDefinitions.SectionStates"/>, like the three sections after it.</param>
/// <param name="SessionsWithoutImprovement">N: an objective needs review after this many. Null: the rule is off.</param>
/// <param name="DaysWithoutSession">D: an objective needs review after this many. Null: the rule is off.</param>
/// <param name="FollowUpCheckDays">M: from the confirmed mastery to the follow-up check. Null: there is none.</param>
/// <param name="MasteryRule">For a new objective whose catalog objective carries none.</param>
/// <param name="GuardianSees">The <see cref="CatalogDefinitions.GuardianParts"/> selected before the Supervisor confirms.</param>
public sealed record IepTemplateSettings(
    string Length,
    int? LengthMonths,
    int NoticeDays,
    int GraceDays,
    string BehaviourPlan,
    string TransitionPlan,
    string FamilyRole,
    string Consultation,
    int? SessionsWithoutImprovement,
    int? DaysWithoutSession,
    int? FollowUpCheckDays,
    MasteryRule MasteryRule,
    IReadOnlyList<string> GuardianSees,
    LocalizedText? WhenToUse);
