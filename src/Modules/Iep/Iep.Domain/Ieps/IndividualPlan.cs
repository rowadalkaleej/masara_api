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
internal sealed class IndividualPlan : IAuditable
{
    /// <summary>From the approval of the diagnosis to the day the IEP should be active.</summary>
    public const int DaysToActivate = 14;

    private readonly List<IepGoal> goals = [];
    private readonly List<IepPoint> points = [];
    private readonly List<IepObjective> objectives = [];
    private readonly List<PresentLevel> presentLevels = [];

    private IndividualPlan()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }

    /// <summary>The approved diagnosis it was made from.</summary>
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

    /// <summary>When a Supervisor pressed start on the first screen; null until then.</summary>
    public DateTimeOffset? SetUpAt { get; private set; }
    public Guid? SetUpBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The Supervisor who approved the diagnosis.</summary>
    public Guid CreatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    public IReadOnlyList<IepGoal> Goals => goals;
    public IReadOnlyList<IepPoint> Points => points;
    public IReadOnlyList<IepObjective> Objectives => objectives;
    public IReadOnlyList<PresentLevel> PresentLevels => presentLevels;

    public PickedAgeRange? AgeRange => AgeRangeId is { } id
        ? new PickedAgeRange(new PickedEntry(id, AgeRangeCode!, AgeRangeNameAr!, AgeRangeNameEn!), AgeRangeStartMonths!.Value, AgeRangeEndMonths!.Value)
        : null;

    public PickedEntry Template => new(TemplateId, TemplateCode, TemplateNameAr, TemplateNameEn);

    /// <summary>Whether anything in it may still change.</summary>
    public bool IsOpen => Status is IepStatus.Draft or IepStatus.Active;

    /// <param name="approvedOn">The day the diagnosis was approved.</param>
    /// <param name="ageRange">The one that holds the age; null when none does.</param>
    public static IndividualPlan Draft(
        Guid studentId, Guid educationalDiagnosisId, DateOnly approvedOn, int ageInMonths, PickedAgeRange? ageRange, PickedTemplate template, Guid by,
        DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        EducationalDiagnosisId = educationalDiagnosisId,
        Status = IepStatus.Draft,
        ActivateBy = approvedOn.AddDays(DaysToActivate),
        AgeInMonths = ageInMonths,
        AgeRangeId = ageRange?.Entry.Id,
        AgeRangeCode = ageRange?.Entry.Code,
        AgeRangeNameAr = ageRange?.Entry.NameAr,
        AgeRangeNameEn = ageRange?.Entry.NameEn,
        AgeRangeStartMonths = ageRange?.StartMonths,
        AgeRangeEndMonths = ageRange?.EndMonths,
        TemplateId = template.Entry.Id,
        TemplateCode = template.Entry.Code,
        TemplateNameAr = template.Entry.NameAr,
        TemplateNameEn = template.Entry.NameEn,
        Length = template.Settings.Length,
        LengthMonths = template.Settings.LengthMonths,
        NoticeDays = template.Settings.NoticeDays,
        GraceDays = template.Settings.GraceDays,
        BehaviourPlan = template.Settings.BehaviourPlan,
        TransitionPlan = template.Settings.TransitionPlan,
        FamilyRole = template.Settings.FamilyRole,
        Consultation = template.Settings.Consultation,
        SessionsWithoutImprovement = template.Settings.SessionsWithoutImprovement,
        DaysWithoutSession = template.Settings.DaysWithoutSession,
        FollowUpCheckDays = template.Settings.FollowUpCheckDays,
        MasterySessions = template.Settings.MasterySessions,
        MasteryConsecutive = template.Settings.MasteryConsecutive,
        GuardianSees = [.. template.Settings.GuardianSees],
        CreatedAt = now,
        CreatedBy = by,
    };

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

    public IepPoint AddPoint(IepGoal goal, AssessedItem item)
    {
        var point = IepPoint.Of(Id, goal.Id, item);
        points.Add(point);
        return point;
    }

    /// <param name="covered">The points it is for, at least one, the most important first. It stands under the goal of the
    /// first.</param>
    /// <param name="responsibleId">Null when nobody is yet.</param>
    public void AddObjective(PickedObjective objective, IReadOnlyList<IepPoint> covered, Guid? responsibleId)
    {
        var added = IepObjective.Of(Id, objective, covered, responsibleId);
        objectives.Add(added);
        foreach (IepPoint point in covered)
        {
            point.CoverWith(added.Id);
        }
    }

    public void AddPresentLevel(PickedEntry domain, BilingualText strengths, BilingualText needs) =>
        presentLevels.Add(PresentLevel.Of(Id, domain, strengths, needs));
}
