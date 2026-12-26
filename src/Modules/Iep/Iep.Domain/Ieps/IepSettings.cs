namespace Iep.Domain.Ieps;

/// <summary>An entry of the catalog as it was when it was picked.</summary>
internal sealed record PickedEntry(Guid Id, string Code, string NameAr, string NameEn);

/// <param name="EndMonths">Not included.</param>
internal sealed record PickedAgeRange(PickedEntry Entry, int StartMonths, int EndMonths);

/// <summary>What an IEP takes from its template, under the names the template has for it. The length, the states of the
/// sections and the parts the guardian sees are values of the catalog.</summary>
/// <param name="LengthMonths">Set when the length is a number of months.</param>
/// <param name="SessionsWithoutImprovement">Null: the rule is off. So for the two after it.</param>
/// <param name="MasterySessions">With <paramref name="MasteryConsecutive"/>, the default mastery rule.</param>
internal sealed record IepSettings(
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
    int MasterySessions,
    bool MasteryConsecutive,
    IReadOnlyList<string> GuardianSees);

internal sealed record PickedTemplate(PickedEntry Entry, IepSettings Settings);
