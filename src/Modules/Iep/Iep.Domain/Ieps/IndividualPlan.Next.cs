namespace Iep.Domain.Ieps;

/// <summary>What an objective starts from on the next IEP.</summary>
/// <param name="IsCorrected">A Supervisor set it, so it does not follow the points.</param>
/// <param name="IsFromSession">It is the result of a session, so it does not follow them either.</param>
internal sealed record StartingBaseline(decimal? Value, DateOnly? On, bool IsCorrected, bool IsFromSession);

/// <summary>What an IEP takes from the one before it. All of it is copied into new rows, so a change on one never shows on the other.</summary>
internal sealed partial class IndividualPlan
{
    /// <summary>The IEP that its placement, services and accommodations came from; null when there was none.</summary>
    public Guid? PreparedFromId { get; private set; }

    /// <summary>When a Supervisor first chose which objectives of the earlier IEP go on, also when they chose none.</summary>
    public DateTimeOffset? ObjectivesChosenAt { get; private set; }

    /// <summary>The next IEP without a re-diagnosis: a Draft with the Age range, the template and every setting of the current one as they are
    /// there, and with what it says about the student. The dates come with the activation.</summary>
    /// <param name="current">With its parts and its objectives. It does not change.</param>
    /// <param name="retired">Entries of the catalog that are no longer active.</param>
    public static IndividualPlan NextOf(
        IndividualPlan current, DateOnly activateBy, int ageInMonths, IReadOnlySet<Guid> retired, Guid by, DateTimeOffset now)
    {
        IndividualPlan next = Draft(
            current.StudentId, current.EducationalDiagnosisId, activateBy, ageInMonths, current.AgeRange, new PickedTemplate(current.Template, current.Settings),
            by, now);
        next.IsAgeRangeChosen = current.IsAgeRangeChosen;
        next.SettingsChangedByHand = [.. current.SettingsChangedByHand];
        next.AddedSections = [.. current.AddedSections];
        (next.FamilyPriorities, next.StudentViews) = (current.FamilyPriorities, current.StudentViews);
        (next.FamilyContactHow, next.FamilyContactHowOften, next.FamilyGuidance) =
            (current.FamilyContactHow, current.FamilyContactHowOften, current.FamilyGuidance);
        next.presentLevels.AddRange(current.presentLevels.Select(l => PresentLevel.Of(
            next.Id, l.Domain, new BilingualText(l.StrengthsAr, l.StrengthsEn), new BilingualText(l.NeedsAr, l.NeedsEn))));
        next.sessionForms.AddRange(
            current.sessionForms.Where(f => !retired.Contains(f.SessionFormId)).Select(f => IepSessionForm.Of(next.Id, f.Entry, f.AddedBy, now)));

        // The points that an objective covers come with that objective.
        foreach (IepPoint point in current.points.Where(p => p.ObjectiveId is null || current.objectives.Single(o => o.Id == p.ObjectiveId).IsPending))
        {
            next.CopyPoint(current, point);
        }

        // Without the link to an objective: nobody has chosen yet which of them go on.
        next.behaviours.AddRange(current.behaviours.Select(b => IepBehaviour.Of(
            next.Id, new BehaviourTerms(b.Behaviour, b.Reason, [.. b.Strategies.Select(s => s.Strategy)], b.ResponsibleId, b.Replacement, b.WhatToDo, null), now)));
        if (current.Transition is { } transition)
        {
            next.Transition = IepTransition.Of(next.Id);
            next.Transition.Take(transition.Type, transition.ExpectedOn);
            foreach (IepTransitionAction open in transition.Actions.Where(a => a.DoneAt is null))
            {
                next.Transition.Add(IepTransitionAction.Of(next.Id, new TransitionActionTerms(open.Description, open.ResponsibleId, open.DueOn)));
            }
        }

        return next;
    }

    /// <summary>What every next IEP has of the one before it, also after a re-diagnosis. Its services and accommodations are rows of their
    /// own.</summary>
    public void ComeAfter(IndividualPlan earlier)
    {
        PreparedFromId = earlier.Id;
        (PlacementKind, PlacementPeriodsPerWeek, PlacementSharedActivities) =
            (earlier.PlacementKind, earlier.PlacementPeriodsPerWeek, earlier.PlacementSharedActivities);
    }

    /// <summary>Those that can go on to the next IEP, the stopped ones included. Not a Mastered or a Pending one, and not a stopped one that is
    /// <see cref="IsReplaced"/>.</summary>
    public IReadOnlyList<IepObjective> ObjectivesToCarry() =>
        [.. objectives.Where(o => !o.IsPending && o.Status != IepObjectiveStatus.Mastered && !IsReplaced(o))];

    /// <summary>The entry of the catalog of a stopped objective is on the IEP once more since: that one goes on, or was mastered.</summary>
    public bool IsReplaced(IepObjective stopped) =>
        stopped is { Status: IepObjectiveStatus.Stopped, CatalogObjectiveId: { } entry }
            && objectives.Any(o => o.Id != stopped.Id && o.CatalogObjectiveId == entry
                && (o.Status != IepObjectiveStatus.Stopped || (o.StoppedAt, o.Id).CompareTo((stopped.StoppedAt, stopped.Id)) > 0));

    /// <summary>The objective here that goes on with one of the earlier IEP: it was taken over, or the same entry was picked again.</summary>
    public IepObjective? TakenFrom(IepObjective earlier) =>
        objectives.SingleOrDefault(o => o.CarriedOverFromId == earlier.Id) ?? (earlier.CatalogObjectiveId is { } entry ? ObjectiveWith(entry) : null);

    /// <summary>A Supervisor made their first choice among the objectives of the earlier IEP. More can be taken after it.</summary>
    /// <returns>False when somebody chose before.</returns>
    public bool ChooseObjectives(DateTimeOffset now)
    {
        if (ObjectivesChosenAt is not null)
        {
            return false;
        }

        (ObjectivesChosenAt, ChangedAt) = (now, now);
        return true;
    }

    /// <summary>Takes an objective over with its goal, its points and what the family practises for it. A point that has another objective here
    /// stays with that one.</summary>
    /// <param name="earlier">The IEP it is on, with its parts.</param>
    /// <param name="responsibleId">Null when nobody with access is responsible for it.</param>
    public IReadOnlyList<IepChange> TakeObjective(
        IndividualPlan earlier, IepObjective objective, StartingBaseline baseline, Guid? responsibleId, DateTimeOffset now)
    {
        IepGoal of = earlier.goals.Single(g => g.Id == objective.GoalId);
        IepGoal goal = GoalOf(of.Domain, of.Subject);
        List<IepPoint> covered = [];
        foreach (IepPoint point in earlier.PointsOf(objective))
        {
            IepPoint own = points.SingleOrDefault(p => p.SkillItemId == point.SkillItemId) ?? CopyPoint(earlier, point);
            if (IsFree(own))
            {
                covered.Add(own);
            }
        }

        MoveTo(goal, covered);
        IepObjective taken = Add(objective.CarryTo(Id, goal.Id, baseline, responsibleId, now), covered);
        if (taken.HasDefaultRule)
        {
            taken.GoBy(MasterySessions, MasteryConsecutive);
        }

        IReadOnlyList<IepChange> practised =
            earlier.familyPractices.SingleOrDefault(p => p.ObjectiveId == objective.Id) is { } practice ? GoOnPractising(taken, practice, now) : [];
        return Changed([.. AdditionOf(taken, covered), .. practised, .. SettleFamilyRole(now)], now);
    }

    private IReadOnlyList<IepChange> GoOnPractising(IepObjective objective, IepFamilyPractice earlier, DateTimeOffset now)
    {
        // What the catalog filled in comes and goes with the section.
        if (earlier.IsPrefilled && !IsShown(IepSection.FamilyRole))
        {
            objective.ReturnFamilyActivity();
            return [];
        }

        familyPractices.Add(IepFamilyPractice.Of(objective, earlier.Instruction, earlier.IsPrefilled, now));
        return ChangedIn(IepSection.FamilyRole, [objective.ChangeOf("instruction", null, IepValue.Of(earlier.Instruction))], now);
    }

    private IepPoint CopyPoint(IndividualPlan earlier, IepPoint point)
    {
        IepGoal of = earlier.goals.Single(g => g.Id == point.GoalId);
        IepPoint copy = point.CopyTo(Id, GoalOf(of.Domain, of.Subject).Id);
        points.Add(copy);
        return copy;
    }
}
