using System.Globalization;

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
    IReadOnlyList<string> GuardianSees)
{
    /// <summary>A value of a setting, as the history shows it. A length and a mastery rule are one setting with two
    /// values.</summary>
    private sealed record Part(string Setting, string Field, string? Value);

    private Part[] Parts =>
    [
        new("length", "length", Length),
        new("length", "lengthMonths", Text(LengthMonths)),
        new("noticeDays", "noticeDays", Text(NoticeDays)),
        new("graceDays", "graceDays", Text(GraceDays)),
        new("behaviourPlan", "behaviourPlan", BehaviourPlan),
        new("transitionPlan", "transitionPlan", TransitionPlan),
        new("familyRole", "familyRole", FamilyRole),
        new("consultation", "consultation", Consultation),
        new("sessionsWithoutImprovement", "sessionsWithoutImprovement", Text(SessionsWithoutImprovement)),
        new("daysWithoutSession", "daysWithoutSession", Text(DaysWithoutSession)),
        new("followUpCheckDays", "followUpCheckDays", Text(FollowUpCheckDays)),
        new("masteryRule", "masteryRule.sessions", Text(MasterySessions)),
        new("masteryRule", "masteryRule.consecutive", MasteryConsecutive ? "true" : "false"),
        new("guardianSees", "guardianSees", string.Join(',', GuardianSees.Order(StringComparer.Ordinal))),
    ];

    /// <summary>What differs in <paramref name="next"/>: the names of the settings, and each value.</summary>
    public (IReadOnlyList<string> Settings, IReadOnlyList<IepChange> Changes) ChangesTo(IepSettings next)
    {
        (Part Before, Part After)[] changed = [.. Parts.Zip(next.Parts).Where(p => p.First != p.Second)];
        return (
            [.. changed.Select(c => c.Before.Setting).Distinct()],
            [.. changed.Select(c => new IepChange(c.Before.Field, IepValue.Of(c.Before.Value), IepValue.Of(c.After.Value)))]);
    }

    /// <summary>The settings of <paramref name="template"/>, but for those that a person changed here.</summary>
    public IepSettings ReplacedBy(IepSettings template, IReadOnlyCollection<string> changedByHand)
    {
        return new IepSettings(
            From("length").Length, From("length").LengthMonths, From("noticeDays").NoticeDays, From("graceDays").GraceDays,
            From("behaviourPlan").BehaviourPlan, From("transitionPlan").TransitionPlan, From("familyRole").FamilyRole,
            From("consultation").Consultation, From("sessionsWithoutImprovement").SessionsWithoutImprovement,
            From("daysWithoutSession").DaysWithoutSession, From("followUpCheckDays").FollowUpCheckDays, From("masteryRule").MasterySessions,
            From("masteryRule").MasteryConsecutive, From("guardianSees").GuardianSees);

        IepSettings From(string setting) => changedByHand.Contains(setting) ? this : template;
    }

    private static string? Text(int? number) => number?.ToString(CultureInfo.InvariantCulture);
}

internal sealed record PickedTemplate(PickedEntry Entry, IepSettings Settings);
