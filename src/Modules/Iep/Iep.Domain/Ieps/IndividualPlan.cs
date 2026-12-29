using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>Stored by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum IepStatus
{
    /// <summary>Being prepared. A student has one at a time.</summary>
    Draft,

    /// <summary>In force. A student has one at a time.</summary>
    Active,
    Completed,
    Cancelled,
}

/// <summary>
/// An IEP (glossary: IEP). The class cannot have that name, which is the namespace of the module. It names the student and never
/// the branch: who may do what goes by the branch the student is in now. The names it takes from the catalog are copies, so a
/// later change there leaves it as it is. The audit log leaves out what it says about the student.
/// </summary>
internal sealed partial class IndividualPlan : IAuditable
{
    /// <summary>From the approval of the diagnosis to the day the IEP should be active.</summary>
    public const int DaysToActivate = 14;

    private readonly List<IepGoal> goals = [];
    private readonly List<IepPoint> points = [];
    private readonly List<IepObjective> objectives = [];
    private readonly List<PresentLevel> presentLevels = [];
    private readonly List<IepSessionForm> sessionForms = [];

    private IndividualPlan()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }

    /// <summary>The approved diagnosis it was made from. The next IEP without a re-diagnosis has that of the current one.</summary>
    public Guid EducationalDiagnosisId { get; private set; }
    public IepStatus Status { get; private set; }

    /// <summary>A reminder: nothing is blocked before or after it.</summary>
    public DateOnly ActivateBy { get; private set; }

    /// <summary>The student's age in whole months on the day it was made.</summary>
    public int AgeInMonths { get; private set; }

    // The Age range, all null when it has none.
    public Guid? AgeRangeId { get; private set; }
    public string? AgeRangeCode { get; private set; }
    public string? AgeRangeNameAr { get; private set; }
    public string? AgeRangeNameEn { get; private set; }
    public int? AgeRangeStartMonths { get; private set; }
    public int? AgeRangeEndMonths { get; private set; }

    /// <summary>A Supervisor chose it. False when it follows from the student's age.</summary>
    public bool IsAgeRangeChosen { get; private set; }

    public Guid TemplateId { get; private set; }
    public string TemplateCode { get; private set; } = string.Empty;
    public string TemplateNameAr { get; private set; } = string.Empty;
    public string TemplateNameEn { get; private set; } = string.Empty;

    // The settings, as on IepSettings.
    public string Length { get; private set; } = string.Empty;
    public int? LengthMonths { get; private set; }
    public int NoticeDays { get; private set; }
    public int GraceDays { get; private set; }
    public string BehaviourPlan { get; private set; } = string.Empty;
    public string TransitionPlan { get; private set; } = string.Empty;
    public string FamilyRole { get; private set; } = string.Empty;
    public string Consultation { get; private set; } = string.Empty;
    public int? SessionsWithoutImprovement { get; private set; }
    public int? DaysWithoutSession { get; private set; }
    public int? FollowUpCheckDays { get; private set; }
    public int MasterySessions { get; private set; }
    public bool MasteryConsecutive { get; private set; }
    public IReadOnlyList<string> GuardianSees { get; private set; } = [];

    /// <summary>The names of the settings that a person changed. Another template replaces only the others.</summary>
    public IReadOnlyList<string> SettingsChangedByHand { get; private set; } = [];

    [AuditIgnore]
    public string? FamilyPriorities { get; private set; }

    [AuditIgnore]
    public string? StudentViews { get; private set; }

    // The placement, as on IepPlacement. The columns hold one, and are null while none was chosen.
    public PlacementKind? PlacementKind { get; private set; }
    public int? PlacementPeriodsPerWeek { get; private set; }

    [AuditIgnore]
    public string? PlacementSharedActivities { get; private set; }

    /// <summary>When a Supervisor pressed start on the first screen; null until then.</summary>
    public DateTimeOffset? SetUpAt { get; private set; }
    public Guid? SetUpBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The Supervisor who approved the diagnosis, or who had the Draft made.</summary>
    public Guid CreatedBy { get; private set; }

    /// <summary>The last edit; null while there is none. It moves the version also when only a part of the IEP changes, which has a
    /// row of its own.</summary>
    public DateTimeOffset? ChangedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    public IReadOnlyList<IepGoal> Goals => goals;
    public IReadOnlyList<IepPoint> Points => points;
    public IReadOnlyList<IepObjective> Objectives => objectives;
    public IReadOnlyList<PresentLevel> PresentLevels => presentLevels;
    public IReadOnlyList<IepSessionForm> SessionForms => sessionForms;

    /// <summary>Null while none was chosen.</summary>
    public IepPlacement? Placement => PlacementKind is { } kind ? new IepPlacement(kind, PlacementPeriodsPerWeek, PlacementSharedActivities) : null;

    public PickedAgeRange? AgeRange => AgeRangeId is { } id
        ? new PickedAgeRange(new PickedEntry(id, AgeRangeCode!, AgeRangeNameAr!, AgeRangeNameEn!), AgeRangeStartMonths!.Value, AgeRangeEndMonths!.Value)
        : null;

    public PickedEntry Template => new(TemplateId, TemplateCode, TemplateNameAr, TemplateNameEn);

    public IepSettings Settings => new(
        Length, LengthMonths, NoticeDays, GraceDays, BehaviourPlan, TransitionPlan, FamilyRole, Consultation, SessionsWithoutImprovement,
        DaysWithoutSession, FollowUpCheckDays, MasterySessions, MasteryConsecutive, GuardianSees);

    /// <summary>Whether anything in it may still change.</summary>
    public bool IsOpen => Status is IepStatus.Draft or IepStatus.Active;

    /// <param name="ageRange">Null when it has none.</param>
    public static IndividualPlan Draft(
        Guid studentId, Guid educationalDiagnosisId, DateOnly activateBy, int ageInMonths, PickedAgeRange? ageRange, PickedTemplate template, Guid by,
        DateTimeOffset now)
    {
        IndividualPlan draft = new()
        {
            Id = Guid.CreateVersion7(),
            StudentId = studentId,
            EducationalDiagnosisId = educationalDiagnosisId,
            Status = IepStatus.Draft,
            ActivateBy = activateBy,
            AgeInMonths = ageInMonths,
            CreatedAt = now,
            CreatedBy = by,
        };
        draft.Take(ageRange);
        draft.Take(template.Entry);
        draft.Take(template.Settings);
        return draft;
    }

    /// <summary>A Supervisor gives it this Age range. The template stays: that is a choice of its own.</summary>
    /// <returns>What changed, as after each edit: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> ChooseAgeRange(PickedAgeRange chosen, DateTimeOffset now)
    {
        if (chosen.Entry.Id == AgeRangeId)
        {
            return [];
        }

        IepChange change = new("ageRange", AgeRange is { } old ? IepValue.Of(old.Entry) : null, IepValue.Of(chosen.Entry));
        Take(chosen);
        IsAgeRangeChosen = true;
        ChangedAt = now;
        return [change];
    }

    /// <summary>Only on a Draft. What a person changed stays as it is, and the other settings come from the new template.</summary>
    public IReadOnlyList<IepChange> SwitchTemplate(PickedTemplate template, DateTimeOffset now)
    {
        if (template.Entry.Id == TemplateId)
        {
            return [];
        }

        IepChange change = new("template", IepValue.Of(Template), IepValue.Of(template.Entry));
        IepSettings next = Settings.ReplacedBy(template.Settings, SettingsChangedByHand);
        IReadOnlyList<IepChange> settings = Settings.ChangesTo(next).Changes;
        Take(template.Entry);
        ChangedAt = now;
        return [change, .. settings, .. TakeWithSections(next, now)];
    }

    /// <summary>Marks the settings that differ as changed by hand.</summary>
    public IReadOnlyList<IepChange> ChangeSettings(IepSettings next, DateTimeOffset now)
    {
        (IReadOnlyList<string> settings, IReadOnlyList<IepChange> changes) = Settings.ChangesTo(next);
        if (changes.Count == 0)
        {
            return changes;
        }

        SettingsChangedByHand = [.. SettingsChangedByHand.Union(settings)];
        ChangedAt = now;
        return [.. changes, .. TakeWithSections(next, now)];
    }

    /// <summary>Ends the first screen of a Draft.</summary>
    /// <returns>False when a Supervisor pressed start before.</returns>
    public bool Start(Guid by, DateTimeOffset now)
    {
        if (SetUpAt is not null)
        {
            return false;
        }

        (SetUpAt, SetUpBy, ChangedAt) = (now, by, now);
        return true;
    }

    public IReadOnlyList<IepChange> ChangePresentLevel(PresentLevel level, BilingualText strengths, BilingualText needs, DateTimeOffset now)
    {
        IReadOnlyList<IepChange> changes = level.Change(strengths, needs);
        ChangedAt = changes.Count > 0 ? now : ChangedAt;
        return changes;
    }

    /// <param name="text">Null for none.</param>
    public IReadOnlyList<IepChange> ChangeFamilyPriorities(string? text, DateTimeOffset now)
    {
        IReadOnlyList<IepChange> changes = ChangeOf("familyPriorities", FamilyPriorities, text);
        (FamilyPriorities, ChangedAt) = (text, changes.Count > 0 ? now : ChangedAt);
        return changes;
    }

    /// <param name="text">Null for none.</param>
    public IReadOnlyList<IepChange> ChangeStudentViews(string? text, DateTimeOffset now)
    {
        IReadOnlyList<IepChange> changes = ChangeOf("studentViews", StudentViews, text);
        (StudentViews, ChangedAt) = (text, changes.Count > 0 ? now : ChangedAt);
        return changes;
    }

    /// <summary>The chosen placement takes the place of the one before, with both its fields.</summary>
    public IReadOnlyList<IepChange> ChoosePlacement(IepPlacement chosen, DateTimeOffset now)
    {
        IReadOnlyList<IepChange> changes = ServiceValue.Changed(IepPlacement.ValuesOf(Placement), IepPlacement.ValuesOf(chosen), of: null);
        (PlacementKind, PlacementPeriodsPerWeek, PlacementSharedActivities) = (chosen.Kind, chosen.PeriodsPerWeek, chosen.SharedActivities);
        return Changed(changes, now);
    }

    /// <summary>The system attaches a form to a new Draft.</summary>
    public void AttachSessionForm(PickedEntry form) => sessionForms.Add(IepSessionForm.Of(Id, form, null, CreatedAt));

    /// <param name="latest">The latest version of the form, which an Active IEP holds from now on.</param>
    public IReadOnlyList<IepChange> AddSessionForm(PickedEntry form, int latest, Guid by, DateTimeOffset now)
    {
        sessionForms.Add(IepSessionForm.Of(Id, form, by, now, Status == IepStatus.Active ? latest : null));
        return Changed([new IepChange("sessionForm", null, IepValue.Of(form))], now);
    }

    public IReadOnlyList<IepChange> RemoveSessionForm(IepSessionForm form, DateTimeOffset now)
    {
        sessionForms.Remove(form);
        return Changed([new IepChange("sessionForm", IepValue.Of(form.Entry), null)], now);
    }

    /// <summary>Moves the version of the IEP when one of its parts changed.</summary>
    public void PartChanged(DateTimeOffset now) => ChangedAt = now;

    private static IReadOnlyList<IepChange> ChangeOf(string field, string? before, string? after) =>
        before == after ? [] : [new IepChange(field, IepValue.Of(before), IepValue.Of(after))];

    private void Take(PickedAgeRange? range)
    {
        AgeRangeId = range?.Entry.Id;
        AgeRangeCode = range?.Entry.Code;
        AgeRangeNameAr = range?.Entry.NameAr;
        AgeRangeNameEn = range?.Entry.NameEn;
        AgeRangeStartMonths = range?.StartMonths;
        AgeRangeEndMonths = range?.EndMonths;
    }

    private void Take(PickedEntry template)
    {
        TemplateId = template.Id;
        TemplateCode = template.Code;
        TemplateNameAr = template.NameAr;
        TemplateNameEn = template.NameEn;
    }

    /// <summary>On a Draft, the objectives without a mastery rule of their own go by the default one. On an Active IEP their rule
    /// stays, because results are counted by it.</summary>
    private void Take(IepSettings settings)
    {
        Length = settings.Length;
        LengthMonths = settings.LengthMonths;
        NoticeDays = settings.NoticeDays;
        GraceDays = settings.GraceDays;
        BehaviourPlan = settings.BehaviourPlan;
        TransitionPlan = settings.TransitionPlan;
        FamilyRole = settings.FamilyRole;
        Consultation = settings.Consultation;
        SessionsWithoutImprovement = settings.SessionsWithoutImprovement;
        DaysWithoutSession = settings.DaysWithoutSession;
        FollowUpCheckDays = settings.FollowUpCheckDays;
        MasterySessions = settings.MasterySessions;
        MasteryConsecutive = settings.MasteryConsecutive;
        GuardianSees = [.. settings.GuardianSees];
        if (Status == IepStatus.Draft)
        {
            foreach (IepObjective objective in objectives.Where(o => o.HasDefaultRule))
            {
                objective.GoBy(MasterySessions, MasteryConsecutive);
            }
        }
    }

    /// <summary>The goal of the domain, and of the subject when it has one: there is one for the two.</summary>
    /// <param name="subject">Of an Academic goal; null while no objective gives it one.</param>
    public IepGoal GoalOf(PickedEntry domain, PickedEntry? subject)
    {
        if (goals.SingleOrDefault(g => g.DomainId == domain.Id && g.SubjectId == subject?.Id) is { } known)
        {
            return known;
        }

        var goal = IepGoal.Of(Id, domain, subject);
        goals.Add(goal);
        return goal;
    }

    /// <summary>The goals that hold something, in the order in which they are shown. An Academic goal is left empty when an objective takes its
    /// last point to another subject.</summary>
    public IReadOnlyList<IepGoal> ShownGoals() => InOrder(goals.Where(g => points.Any(p => p.GoalId == g.Id) || objectives.Any(o => o.GoalId == g.Id)));

    /// <summary>By domain, and by subject within the Academic one.</summary>
    public static IReadOnlyList<IepGoal> InOrder(IEnumerable<IepGoal> goals) =>
        [.. goals.OrderBy(g => g.DomainCode, StringComparer.Ordinal).ThenBy(g => g.SubjectId is null).ThenBy(g => g.SubjectCode, StringComparer.Ordinal)];

    public IepPoint AddPoint(IepGoal goal, AssessedItem item)
    {
        var point = IepPoint.Of(Id, goal.Id, item);
        points.Add(point);
        return point;
    }

    /// <summary>The system puts it on the Draft that it makes.</summary>
    /// <param name="covered">The points it is for, at least one, the most important first. It stands under the goal of the
    /// first.</param>
    /// <param name="responsibleId">Null when nobody is yet.</param>
    public void AddObjective(PickedObjective objective, IReadOnlyList<IepPoint> covered, Guid? responsibleId) =>
        AddObjective(objective, covered[0].GoalId, covered, responsibleId, CreatedAt);

    /// <summary>A person puts an objective on it. The Academic points it covers go to the goal of its subject.</summary>
    /// <param name="domain">Of the goal the objective has in the catalog, like <paramref name="subject"/>.</param>
    /// <param name="covered">The most important first. Without points, the objective stands under the goal of its own domain, which is
    /// made when there is none.</param>
    public IReadOnlyList<IepChange> PickObjective(
        PickedObjective objective, PickedEntry domain, PickedEntry? subject, IReadOnlyList<IepPoint> covered, Guid? responsibleId, DateTimeOffset now)
    {
        if (subject is not null)
        {
            MoveTo(GoalOf(domain, subject), covered);
        }

        IepObjective added = AddObjective(objective, covered.Count > 0 ? covered[0].GoalId : GoalOf(domain, subject).Id, covered, responsibleId, now);
        return Changed([.. AdditionOf(added, covered), .. SettleFamilyRole(now)], now);
    }

    /// <summary>A person puts an objective in own words on it, for these points.</summary>
    /// <param name="covered">At least one, the most important first. Those of the same domain go to the goal of the first.</param>
    public (IepObjective Written, IReadOnlyList<IepChange> Changes) WriteObjective(
        PickedObjective objective, IReadOnlyList<IepPoint> covered, Guid? responsibleId, Guid by, DateTimeOffset now)
    {
        IepGoal goal = goals.Single(g => g.Id == covered[0].GoalId);
        MoveTo(goal, covered);
        return Write(objective, goal, covered, responsibleId, by, now);
    }

    /// <summary>The same for a domain, and its subject when it is Academic, without points.</summary>
    public (IepObjective Written, IReadOnlyList<IepChange> Changes) WriteObjective(
        PickedObjective objective, PickedEntry domain, PickedEntry? subject, Guid? responsibleId, Guid by, DateTimeOffset now) =>
        Write(objective, GoalOf(domain, subject), [], responsibleId, by, now);

    private (IepObjective Written, IReadOnlyList<IepChange> Changes) Write(
        PickedObjective objective, IepGoal goal, IReadOnlyList<IepPoint> covered, Guid? responsibleId, Guid by, DateTimeOffset now)
    {
        IepObjective written = Add(IepObjective.Write(Id, goal.Id, objective, covered, responsibleId, by, now), covered);
        return (written, Changed(AdditionOf(written, covered), now));
    }

    /// <summary>On an Active IEP an objective is stopped instead, but a Pending one was never worked on.</summary>
    public bool MayRemove(IepObjective objective) => Status == IepStatus.Draft || objective.IsPending;

    /// <summary>Takes an objective off it. Its points wait for one again.</summary>
    public IReadOnlyList<IepChange> RemoveObjective(IepObjective objective, DateTimeOffset now)
    {
        IReadOnlyList<IepPoint> covered = PointsOf(objective);
        foreach (IepPoint point in covered)
        {
            point.CoverWith(null);
        }

        IReadOnlyList<IepChange> inSections = LeaveSections(objective, now);
        objectives.Remove(objective);
        return Changed([.. AdditionOf(objective, covered).Select(c => c with { Before = c.After, After = null }), .. inSections], now);
    }

    private static IReadOnlyList<IepChange> AdditionOf(IepObjective added, IReadOnlyList<IepPoint> covered) =>
    [
        new IepChange("objective", null, IepValue.Of(added.Performance)),
        .. covered.Count > 0 ? [added.ChangeOf("points", null, IepPoint.NamesOf(covered))] : Array.Empty<IepChange>(),
    ];

    private IepObjective AddObjective(
        PickedObjective objective, Guid goalId, IReadOnlyList<IepPoint> covered, Guid? responsibleId, DateTimeOffset now) =>
        Add(IepObjective.Of(Id, goalId, objective, covered, responsibleId, now), covered);

    private IepObjective Add(IepObjective added, IReadOnlyList<IepPoint> covered)
    {
        objectives.Add(added);
        foreach (IepPoint point in covered)
        {
            point.CoverWith(added.Id);
        }

        return added;
    }

    /// <summary>Those of the points that are in the domain of the goal.</summary>
    private void MoveTo(IepGoal goal, IReadOnlyList<IepPoint> moved)
    {
        foreach (IepPoint point in moved.Where(p => goals.Single(g => g.Id == p.GoalId).DomainId == goal.DomainId))
        {
            point.MoveTo(goal);
        }
    }

    /// <summary>The most important first.</summary>
    public IReadOnlyList<IepPoint> PointsOf(IepObjective objective) => InOrder(points.Where(p => p.ObjectiveId == objective.Id));

    public static IReadOnlyList<IepPoint> InOrder(IEnumerable<IepPoint> points) =>
        [.. points.OrderBy(p => p.Priority ?? int.MaxValue).ThenBy(p => p.NameEn, StringComparer.Ordinal)];

    /// <summary>Whether a point can get an objective: it has none, or only one that was stopped.</summary>
    public bool IsFree(IepPoint point) =>
        point.ObjectiveId is not { } id || objectives.Single(o => o.Id == id).Status == IepObjectiveStatus.Stopped;

    /// <summary>The one that has this entry of the catalog and was not stopped.</summary>
    public IepObjective? ObjectiveWith(Guid catalogObjectiveId) =>
        objectives.SingleOrDefault(o => o.CatalogObjectiveId == catalogObjectiveId && o.Status != IepObjectiveStatus.Stopped);

    /// <param name="covered">Every point it covers from now on, the most important first; the others wait for an objective
    /// again.</param>
    /// <param name="targetReason">Why it gets another target. Kept only when <see cref="NeedsTargetReason"/>.</param>
    public IReadOnlyList<IepChange> ChangeObjective(
        IepObjective objective, ObjectiveEdit next, IReadOnlyList<IepPoint> covered, string? targetReason, DateTimeOffset now)
    {
        IReadOnlyList<IepPoint> before = PointsOf(objective);
        bool keepsReason = NeedsTargetReason(objective, next);
        IReadOnlyList<IepChange> changes = Marked(objective, () => objective.Change(next, before, covered), now);
        if (keepsReason)
        {
            changes = [.. changes, objective.ChangeOf("reason", null, IepValue.Of(targetReason))];
        }

        foreach (IepPoint point in before.Except(covered))
        {
            point.CoverWith(null);
        }

        foreach (IepPoint point in covered)
        {
            point.CoverWith(objective.Id);
        }

        MoveTo(goals.Single(g => g.Id == objective.GoalId), covered);
        return Changed(changes, now);
    }

    /// <summary>A Supervisor sets the baseline of an objective by hand.</summary>
    public IReadOnlyList<IepChange> CorrectBaseline(IepObjective objective, decimal baseline, DateOnly on, string reason, DateTimeOffset now) =>
        Changed(Marked(objective, () => objective.CorrectBaseline(baseline, on, reason), now), now);

    /// <summary>Whether the edit is a change of the target that a progress report tells the guardians: then it has a reason.</summary>
    public bool NeedsTargetReason(IepObjective objective, ObjectiveEdit next) => IsMarked(objective) && objective.ChangesTarget(next);

    private IReadOnlyList<IepChange> Marked(IepObjective objective, Func<IReadOnlyList<IepChange>> change, DateTimeOffset now) =>
        IsMarked(objective) ? objective.Marked(change, now) : change();

    /// <summary>The chart begins with the activation, and a Pending objective has none yet.</summary>
    private bool IsMarked(IepObjective objective) => Status == IepStatus.Active && !objective.IsPending;

    public IReadOnlyList<IepChange> StopObjective(IepObjective objective, string reason, Guid by, DateTimeOffset now) =>
        Changed(objective.Stop(reason, PointsOf(objective), by, now), now);

    /// <summary>Its follow-up check is as many days away as the settings say now. A later change of them moves no day that is set.</summary>
    /// <param name="reason">Null for none.</param>
    /// <param name="today">In the branch.</param>
    public IReadOnlyList<IepChange> MasterObjective(IepObjective objective, string? reason, DateOnly today, Guid by, DateTimeOffset now) =>
        Changed(objective.Master(reason, FollowUpCheckDays is { } days ? today.AddDays(days) : null, by, now), now);

    /// <summary>With its family activity, when the family role came on the IEP while it was Mastered.</summary>
    /// <param name="today">In the branch.</param>
    public IReadOnlyList<IepChange> ReopenObjective(IepObjective objective, DateOnly today, DateTimeOffset now) =>
        Changed([.. objective.Reopen(today, now), .. SettleFamilyRole(now)], now);

    /// <summary>The same with what changed, when anything did.</summary>
    public IReadOnlyList<IepChange> Changed(IReadOnlyList<IepChange> changes, DateTimeOffset now)
    {
        if (changes.Count > 0)
        {
            PartChanged(now);
        }

        return changes;
    }

    /// <summary>A person adds the present level of a domain that has none.</summary>
    public IReadOnlyList<IepChange> AddPresentLevel(PickedEntry domain, BilingualText strengths, BilingualText needs, DateTimeOffset now)
    {
        var level = PresentLevel.Of(Id, domain, new BilingualText(null, null), new BilingualText(null, null));
        presentLevels.Add(level);
        return ChangePresentLevel(level, strengths, needs, now);
    }

    public void AddPresentLevel(PickedEntry domain, BilingualText strengths, BilingualText needs) =>
        presentLevels.Add(PresentLevel.Of(Id, domain, strengths, needs));
}
