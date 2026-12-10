using SharedKernel;

namespace Diagnosis.Domain.Evaluations;

/// <summary>A level of the item's scale, frozen when the item was added (the Catalog scale may change later).</summary>
internal sealed record ScaleLevelSnapshot(int Value, string Code, string NameAr, string NameEn, bool MeetsMastery);

/// <summary>An answer: a scale level, a number, or not assessed / not applicable, with a note.</summary>
internal sealed record Answer(ResultState State, int? Level, decimal? Number, string? Note, Guid? By, DateTimeOffset At);

/// <summary>What an item is built from (a metric resolved against the Catalog).</summary>
internal sealed record ItemSource(
    Guid SkillId, int SkillRevision, string SkillCode, string NameAr, string NameEn, string? ObservableBehaviorAr, string? ObservableBehaviorEn,
    Guid HeadingId, string HeadingNameAr, string HeadingNameEn, Guid? ScaleId, int? ScaleRevision, string? ScaleCode, IReadOnlyList<ScaleLevelSnapshot> Levels,
    decimal? Threshold, bool HigherIsBetter, Respondent Respondent, bool Required, bool IsCore, IReadOnlyList<Guid> SourceDiagnosisIds, Discipline Discipline,
    Guid? SubjectId);

/// <summary>
/// An evaluation of a student (R6): items = the core metrics plus the metrics of the student's open diagnoses, one per
/// skill, grouped in sections per discipline. Assignees fill and submit their section (E4); once every section is
/// submitted, weak points get default decisions (E9) that the supervisor sets and approves (E2), choosing what parents
/// see (E6). Approved and cancelled evaluations are read-only.
/// </summary>
internal sealed class Evaluation : IAuditable
{
    public const int TextMaxLength = 4000;

    private readonly List<EvaluationSection> _sections = [];
    private readonly List<EvaluationItem> _items = [];

    private Evaluation()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid? AcademicYearId { get; private set; }
    public EvaluationType Type { get; private set; }
    public EvaluationStatus Status { get; private set; }
    public Guid? PreviousEvaluationId { get; private set; }
    public string? Reason { get; private set; }
    public string? Summary { get; private set; }
    public ParentVisibility ParentVisibility { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public Guid? StartedBy { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public uint Version { get; private set; }

    public IReadOnlyList<EvaluationSection> Sections => _sections;
    public IReadOnlyList<EvaluationItem> Items => _items;

    public bool IsLocked => Status is EvaluationStatus.Approved or EvaluationStatus.Cancelled;

    /// <summary>Parents answer their items until the evaluation is submitted (E1).</summary>
    public bool ParentQuestionnaireOpen => Status == EvaluationStatus.InProgress && _items.Any(i => i.IsActive && i.Respondent != Respondent.Staff);

    public static Evaluation Start(Guid studentId, Guid branchId, Guid? yearId, EvaluationType type, Guid? previousId, string? reason, Guid? by, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(), StudentId = studentId, BranchId = branchId, AcademicYearId = yearId, Type = type, Status = EvaluationStatus.InProgress,
            PreviousEvaluationId = previousId, Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), StartedAt = now, StartedBy = by,
            ParentVisibility = ParentVisibility.None,
        };

    public EvaluationSection SectionFor(Discipline discipline, Guid? subjectId)
    {
        Guid? subject = discipline == Discipline.SubjectTeacher ? subjectId : null;
        EvaluationSection? section = _sections.FirstOrDefault(s => s.Discipline == discipline && s.SubjectId == subject);
        if (section is null)
        {
            section = EvaluationSection.Create(Id, discipline, subject);
            _sections.Add(section);
        }

        return section;
    }

    /// <summary>Adds an item (one per skill); a section that was submitted is reopened.</summary>
    public EvaluationItem? AddItem(ItemSource source)
    {
        if (_items.Any(i => i.IsActive && i.SkillId == source.SkillId))
        {
            return null;
        }

        EvaluationSection section = SectionFor(source.Discipline, source.SubjectId);
        var item = EvaluationItem.Create(Id, section.Id, source, _items.Count + 1);
        _items.Add(item);
        if (section.Status == SectionStatus.Submitted)
        {
            section.Reopen(null);
            Status = EvaluationStatus.InProgress;
        }

        return item;
    }

    public static void RemoveItem(EvaluationItem item, string? reason) => item.Remove(reason);

    /// <summary>Submits a section; returns true when every section with items is now submitted (the evaluation waits
    /// for the decisions, with defaults set on weak points).</summary>
    public bool SubmitSection(EvaluationSection section, Guid? by, DateTimeOffset now)
    {
        section.Submit(by, now);
        IEnumerable<EvaluationSection> active = _sections.Where(s => _items.Any(i => i.IsActive && i.SectionId == s.Id));
        if (!active.All(s => s.Status == SectionStatus.Submitted))
        {
            return false;
        }

        Status = EvaluationStatus.Submitted;
        SubmittedAt = now;
        foreach (EvaluationItem item in _items.Where(i => i.IsActive))
        {
            item.ComputeWeak();
        }

        return true;
    }

    public void ReturnSection(EvaluationSection section, string reason)
    {
        section.Reopen(reason);
        Status = EvaluationStatus.InProgress;
        SubmittedAt = null;
    }

    public bool SectionComplete(EvaluationSection section) =>
        _items.Where(i => i.IsActive && i.SectionId == section.Id && i.Required && i.Respondent != Respondent.Parent).All(i => i.Staff is not null);

    public void SetSummary(string? summary) => Summary = string.IsNullOrWhiteSpace(summary) ? null : summary.Trim();

    public bool AllWeakDecided => _items.Where(i => i.IsActive && i.IsWeak).All(i => i.Decision is not null);

    public void Approve(ParentVisibility visibility, Guid? by, DateTimeOffset now)
    {
        ParentVisibility = visibility;
        Status = EvaluationStatus.Approved;
        ApprovedAt = now;
        ApprovedBy = by;
    }

    public void Cancel(string? reason, DateTimeOffset now)
    {
        Status = EvaluationStatus.Cancelled;
        CancelledAt = now;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            Reason = reason.Trim();
        }
    }
}

internal sealed class EvaluationSection
{
    private EvaluationSection()
    {
    }

    public Guid Id { get; private set; }
    public Guid EvaluationId { get; private set; }
    public Discipline Discipline { get; private set; }
    public Guid? SubjectId { get; private set; }
    public Guid? AssigneeId { get; private set; }
    public SectionStatus Status { get; private set; }
    public string? Strengths { get; private set; }
    public string? Weaknesses { get; private set; }
    public string? ReturnReason { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public Guid? SubmittedBy { get; private set; }

    public static EvaluationSection Create(Guid evaluationId, Discipline discipline, Guid? subjectId) =>
        new() { Id = Guid.CreateVersion7(), EvaluationId = evaluationId, Discipline = discipline, SubjectId = subjectId, Status = SectionStatus.Open };

    public void Assign(Guid? userId) => AssigneeId = userId;

    public void SetTexts(string? strengths, string? weaknesses)
    {
        Strengths = string.IsNullOrWhiteSpace(strengths) ? null : strengths.Trim();
        Weaknesses = string.IsNullOrWhiteSpace(weaknesses) ? null : weaknesses.Trim();
    }

    public void Submit(Guid? by, DateTimeOffset now)
    {
        Status = SectionStatus.Submitted;
        SubmittedAt = now;
        SubmittedBy = by;
        ReturnReason = null;
    }

    public void Reopen(string? reason)
    {
        Status = reason is null ? SectionStatus.Open : SectionStatus.Returned;
        ReturnReason = reason;
        SubmittedAt = null;
        SubmittedBy = null;
    }
}

internal sealed class EvaluationItem
{
    public const int NoteMaxLength = 1000;

    private EvaluationItem()
    {
    }

    public Guid Id { get; private set; }
    public Guid EvaluationId { get; private set; }
    public Guid SectionId { get; private set; }
    public int Sequence { get; private set; }
    public Guid SkillId { get; private set; }
    public int SkillRevision { get; private set; }
    public string SkillCode { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string NameEn { get; private set; } = null!;
    public string? ObservableBehaviorAr { get; private set; }
    public string? ObservableBehaviorEn { get; private set; }
    public Guid HeadingId { get; private set; }
    public string HeadingNameAr { get; private set; } = null!;
    public string HeadingNameEn { get; private set; } = null!;
    public Guid? ScaleId { get; private set; }
    public int? ScaleRevision { get; private set; }
    public string? ScaleCode { get; private set; }
    public IReadOnlyList<ScaleLevelSnapshot> Levels { get; private set; } = [];
    public decimal? Threshold { get; private set; }
    public bool HigherIsBetter { get; private set; }
    public Respondent Respondent { get; private set; }
    public bool Required { get; private set; }
    public bool IsCore { get; private set; }
    public IReadOnlyList<Guid> SourceDiagnosisIds { get; private set; } = [];
    public bool IsActive { get; private set; }
    public string? RemovedReason { get; private set; }
    public Answer? Staff { get; private set; }
    public Answer? Parent { get; private set; }
    public bool IsWeak { get; private set; }
    public WeakPointDecision? Decision { get; private set; }
    public int? Priority { get; private set; }
    public string? DecisionNote { get; private set; }

    public static EvaluationItem Create(Guid evaluationId, Guid sectionId, ItemSource s, int sequence) =>
        new()
        {
            Id = Guid.CreateVersion7(), EvaluationId = evaluationId, SectionId = sectionId, Sequence = sequence, SkillId = s.SkillId, SkillRevision = s.SkillRevision,
            SkillCode = s.SkillCode, NameAr = s.NameAr, NameEn = s.NameEn, ObservableBehaviorAr = s.ObservableBehaviorAr, ObservableBehaviorEn = s.ObservableBehaviorEn,
            HeadingId = s.HeadingId, HeadingNameAr = s.HeadingNameAr, HeadingNameEn = s.HeadingNameEn, ScaleId = s.ScaleId, ScaleRevision = s.ScaleRevision,
            ScaleCode = s.ScaleCode, Levels = [.. s.Levels.OrderBy(l => l.Value)], Threshold = s.Threshold, HigherIsBetter = s.HigherIsBetter,
            Respondent = s.Respondent, Required = s.Required, IsCore = s.IsCore, SourceDiagnosisIds = s.SourceDiagnosisIds, IsActive = true,
        };

    public void Remove(string? reason)
    {
        IsActive = false;
        RemovedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }

    /// <summary>Whether an answer fits the item: a level of its scale, or a number for a numeric item.</summary>
    public bool Fits(ResultState state, int? level, decimal? number) => state switch
    {
        ResultState.Scored when ScaleId is not null => level is { } l && Levels.Any(x => x.Value == l) && number is null,
        ResultState.Scored => number is not null && level is null,
        _ => level is null && number is null,
    };

    public void AnswerStaff(Answer? answer) => Staff = answer;

    public void AnswerParent(Answer? answer) => Parent = answer;

    /// <summary>E9: the staff answer is below the scale's lowest mastery level (or on the wrong side of the numeric
    /// threshold). The default decision is Add to IEP for the scale's lowest level, Monitor otherwise.</summary>
    public void ComputeWeak()
    {
        IsWeak = false;
        if (Staff is not { State: ResultState.Scored } answer || Respondent == Respondent.Parent)
        {
            Decision = null;
            return;
        }

        if (ScaleId is not null && answer.Level is { } level)
        {
            int? mastery = Levels.Where(l => l.MeetsMastery).Select(l => (int?)l.Value).Min();
            IsWeak = mastery is { } m && level < m;
            if (IsWeak && Decision is null)
            {
                Decision = level == Levels.Min(l => l.Value) ? WeakPointDecision.AddToIep : WeakPointDecision.Monitor;
            }
        }
        else if (Threshold is { } t && answer.Number is { } n)
        {
            IsWeak = HigherIsBetter ? n < t : n > t;
            if (IsWeak && Decision is null)
            {
                Decision = WeakPointDecision.AddToIep;
            }
        }

        if (!IsWeak)
        {
            Decision = null;
            Priority = null;
            DecisionNote = null;
        }
    }

    public void Decide(WeakPointDecision decision, int? priority, string? note)
    {
        Decision = decision;
        Priority = priority;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }

    /// <summary>Whether a scored answer meets mastery (for the comparison).</summary>
    public bool? AtMastery(Answer? answer)
    {
        if (answer is not { State: ResultState.Scored })
        {
            return null;
        }

        if (ScaleId is not null && answer.Level is { } level)
        {
            int? mastery = Levels.Where(l => l.MeetsMastery).Select(l => (int?)l.Value).Min();
            return mastery is { } m ? level >= m : null;
        }

        return Threshold is { } t && answer.Number is { } n ? (HigherIsBetter ? n >= t : n <= t) : null;
    }
}
